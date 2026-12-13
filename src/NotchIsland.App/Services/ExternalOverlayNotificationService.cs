using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NotchIsland.App.Interop;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Captures alert content from suppressed external notification overlay windows (such as Sheed Notification)
/// using COM UI Automation on a dedicated MTA worker thread, forwards them to DynamicNotifier,
/// and dismisses the underlying card so the external window collapses cleanly.
/// </summary>
public sealed class ExternalOverlayNotificationService : IDisposable
{
    private const int TreeScopeChildren = 2;
    private const int TreeScopeDescendants = 4;
    private const int UIAInvokePatternId = 10000;
    private static readonly TimeSpan DedupeWindow = TimeSpan.FromSeconds(20);

    private readonly WindowsNotificationService _notificationService;
    private readonly ConcurrentQueue<IntPtr> _pendingHwnds = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Dictionary<string, DateTimeOffset> _recentEmitted = new(StringComparer.Ordinal);
    private readonly Thread _workerThread;

    private volatile bool _enabled = true;
    private volatile bool _captureToIsland = true;
    private volatile bool _disposed;

    public ExternalOverlayNotificationService(WindowsNotificationService notificationService)
    {
        _notificationService = notificationService;
        _workerThread = new Thread(WorkerLoop)
        {
            Name = "ExternalOverlayNotificationUIA",
            IsBackground = true
        };
        _workerThread.SetApartmentState(ApartmentState.MTA);
        _workerThread.Start();
    }

    public void Configure(bool suppressExternalPopups, bool captureToIsland)
    {
        _enabled = suppressExternalPopups;
        _captureToIsland = captureToIsland;
    }

    public void NotifyOverlayDetected(IntPtr hwnd)
    {
        if (_disposed || !_enabled || hwnd == IntPtr.Zero)
        {
            return;
        }

        _pendingHwnds.Enqueue(hwnd);
        _signal.Set();
    }

    private void WorkerLoop()
    {
        IUIAutomation? uia = null;
        try
        {
            uia = (IUIAutomation)new CUIAutomation();
        }
        catch
        {
            return;
        }

        IntPtr trackedPersistentHwnd = IntPtr.Zero;
        int followUpChecksRemaining = 0;

        while (!_disposed)
        {
            var waitMs = followUpChecksRemaining > 0 ? 1200 : Timeout.Infinite;
            _signal.WaitOne(waitMs);
            if (_disposed)
            {
                break;
            }

            var batch = new HashSet<nint>();
            while (_pendingHwnds.TryDequeue(out var hwnd))
            {
                if (hwnd != IntPtr.Zero)
                {
                    batch.Add((nint)hwnd);
                }
            }

            if (batch.Count == 0 && followUpChecksRemaining > 0 && trackedPersistentHwnd != IntPtr.Zero)
            {
                followUpChecksRemaining--;
                batch.Add((nint)trackedPersistentHwnd);
            }

            if (batch.Count == 0 || !_enabled)
            {
                continue;
            }

            // Allow WPF layout & bindings a brief moment to populate text blocks after initial Show().
            Thread.Sleep(55);
            if (_disposed)
            {
                break;
            }

            // Drain any additional coalesced events queued during settle delay.
            while (_pendingHwnds.TryDequeue(out var extraHwnd))
            {
                if (extraHwnd != IntPtr.Zero)
                {
                    batch.Add((nint)extraHwnd);
                }
            }

            foreach (var raw in batch)
            {
                if (_disposed || !_enabled)
                {
                    break;
                }

                var hwnd = (IntPtr)raw;
                var outcome = ProcessWindow(uia, hwnd);
                if (outcome == ProcessOutcome.RetryOnce)
                {
                    Thread.Sleep(110);
                    if (!_disposed && _enabled)
                    {
                        outcome = ProcessWindow(uia, hwnd);
                    }
                }

                if (outcome == ProcessOutcome.HasNonDismissedCards)
                {
                    trackedPersistentHwnd = hwnd;
                    followUpChecksRemaining = 12;
                }
                else if (outcome == ProcessOutcome.DismissedMoreMayBeQueued)
                {
                    // Invoking CloseButton may promote a queued notification inside SheedNotification.
                    Thread.Sleep(120);
                    if (!_disposed && _enabled)
                    {
                        var followUp = ProcessWindow(uia, hwnd);
                        if (followUp == ProcessOutcome.HasNonDismissedCards)
                        {
                            trackedPersistentHwnd = hwnd;
                            followUpChecksRemaining = 12;
                        }
                    }
                }
                else if (outcome == ProcessOutcome.EmptyOrDismissed && (nint)trackedPersistentHwnd == raw)
                {
                    trackedPersistentHwnd = IntPtr.Zero;
                    followUpChecksRemaining = 0;
                }
            }
        }

        if (uia is not null && Marshal.IsComObject(uia))
        {
            try
            {
                Marshal.FinalReleaseComObject(uia);
            }
            catch
            {
            }
        }
    }

    private enum ProcessOutcome
    {
        EmptyOrDismissed = 0,
        RetryOnce = 1,
        HasNonDismissedCards = 2,
        DismissedMoreMayBeQueued = 3
    }

    private ProcessOutcome ProcessWindow(IUIAutomation uia, IntPtr hwnd)
    {
        if (Win32Native.IsWindowVisible(hwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_HIDE);
        }

        List<CapturedCard> cards;
        try
        {
            cards = ExtractCards(uia, hwnd);
        }
        catch
        {
            return ProcessOutcome.EmptyOrDismissed;
        }

        if (cards.Count == 0)
        {
            return ProcessOutcome.RetryOnce;
        }

        var now = DateTimeOffset.UtcNow;
        PruneDedupeCache(now);

        var anyUndismissed = false;
        var anyInvoked = false;
        foreach (var card in cards)
        {
            if (card.Payload is not null && ShouldEmit(card.Payload.DedupeKey, now))
            {
                _recentEmitted[card.Payload.DedupeKey] = now;
                if (_captureToIsland)
                {
                    _notificationService.PublishExternalNotification(
                        card.Payload.AppId,
                        card.Payload.AppName,
                        card.Payload.Title,
                        card.Payload.Body);
                }
            }

            if (card.CloseButton is not null)
            {
                if (TryInvoke(card.CloseButton))
                {
                    anyInvoked = true;
                }
                else
                {
                    anyUndismissed = true;
                }
            }
            else
            {
                anyUndismissed = true;
            }
        }

        if (anyUndismissed)
        {
            return ProcessOutcome.HasNonDismissedCards;
        }

        return anyInvoked ? ProcessOutcome.DismissedMoreMayBeQueued : ProcessOutcome.EmptyOrDismissed;
    }

    private bool ShouldEmit(string key, DateTimeOffset now)
    {
        if (_recentEmitted.TryGetValue(key, out var last) && now - last < DedupeWindow)
        {
            return false;
        }
        return true;
    }

    private void PruneDedupeCache(DateTimeOffset now)
    {
        if (_recentEmitted.Count < 32)
        {
            return;
        }

        var cutoff = now - TimeSpan.FromMinutes(5);
        var stale = new List<string>();
        foreach (var (k, v) in _recentEmitted)
        {
            if (v < cutoff)
            {
                stale.Add(k);
            }
        }
        foreach (var k in stale)
        {
            _recentEmitted.Remove(k);
        }
    }

    private static List<CapturedCard> ExtractCards(IUIAutomation uia, IntPtr hwnd)
    {
        var results = new List<CapturedCard>();
        if (uia.ElementFromHandle(hwnd, out var root) != 0 || root is null)
        {
            return results;
        }

        if (uia.CreateTrueCondition(out var trueCondition) != 0 || trueCondition is null)
        {
            return results;
        }

        if (root.FindAll(TreeScopeChildren, trueCondition, out var children) == 0 && children is not null)
        {
            children.get_Length(out var childCount);
            for (var i = 0; i < childCount; i++)
            {
                children.GetElement(i, out var child);
                if (child is null)
                {
                    continue;
                }

                var card = ParseSubtreeAsCard(child, trueCondition);
                if (card is not null)
                {
                    results.Add(card);
                }
            }
        }

        if (results.Count == 0)
        {
            var fallback = ParseSubtreeAsCard(root, trueCondition);
            if (fallback is not null)
            {
                results.Add(fallback);
            }
        }

        return results;
    }

    private static CapturedCard? ParseSubtreeAsCard(IUIAutomationElement container, IUIAutomationCondition trueCondition)
    {
        if (container.FindAll(TreeScopeDescendants, trueCondition, out var descendants) != 0 || descendants is null)
        {
            return null;
        }

        descendants.get_Length(out var count);
        if (count == 0)
        {
            return null;
        }

        string? appName = null;
        string? message = null;
        string? groupedCount = null;
        string? extra1 = null;
        string? extra2 = null;
        string? statusTitle = null;
        string? statusSubtitle = null;
        IUIAutomationElement? closeButton = null;

        for (var i = 0; i < count; i++)
        {
            descendants.GetElement(i, out var el);
            if (el is null)
            {
                continue;
            }

            el.get_CurrentAutomationId(out var aid);
            if (string.IsNullOrEmpty(aid))
            {
                continue;
            }

            switch (aid)
            {
                case "NotificationIconImage":
                    el.get_CurrentHelpText(out var help);
                    if (!string.IsNullOrWhiteSpace(help))
                    {
                        appName = help;
                    }
                    break;

                case "MessageTextBlock":
                    el.get_CurrentName(out message);
                    break;

                case "GroupedNotificationCountTextBlock":
                    if (IsOnScreen(el))
                    {
                        el.get_CurrentName(out groupedCount);
                    }
                    break;

                case "ExtraInfo1TextBlock":
                    if (IsOnScreen(el))
                    {
                        el.get_CurrentName(out extra1);
                    }
                    break;

                case "ExtraInfo2TextBlock":
                    if (IsOnScreen(el))
                    {
                        el.get_CurrentName(out extra2);
                    }
                    break;

                case "TitleTextBlock":
                    el.get_CurrentName(out statusTitle);
                    break;

                case "SubtitleTextBlock":
                    if (IsOnScreen(el))
                    {
                        el.get_CurrentName(out statusSubtitle);
                    }
                    break;

                case "CloseButton":
                    if (IsOnScreen(el) && el.get_CurrentIsEnabled(out var isEnabled) == 0 && isEnabled != 0)
                    {
                        closeButton = el;
                    }
                    break;
            }
        }

        var payload = ExternalNotificationFormatter.Format(
            appName,
            !string.IsNullOrWhiteSpace(message) ? message : statusTitle,
            groupedCount,
            !string.IsNullOrWhiteSpace(message) ? extra1 : statusSubtitle,
            !string.IsNullOrWhiteSpace(message) ? extra2 : null);

        if (payload is null && closeButton is null)
        {
            return null;
        }

        return new CapturedCard(payload, closeButton);
    }

    private static bool IsOnScreen(IUIAutomationElement el) =>
        el.get_CurrentIsOffscreen(out var isOffscreen) == 0 && isOffscreen == 0;

    private static bool TryInvoke(IUIAutomationElement button)
    {
        try
        {
            if (button.GetCurrentPattern(UIAInvokePatternId, out var patternObj) == 0 &&
                patternObj is IUIAutomationInvokePattern invokePattern)
            {
                return invokePattern.Invoke() == 0;
            }
        }
        catch
        {
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _signal.Set();
        try
        {
            _workerThread.Join(500);
        }
        catch
        {
        }
        _signal.Dispose();
    }

    private sealed record CapturedCard(ExternalNotificationPayload? Payload, IUIAutomationElement? CloseButton);

    [ComImport]
    [Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class CUIAutomation
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        int ElementFromHandle(IntPtr hwnd, out IUIAutomationElement element);
        void ElementFromPoint();
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        int CreateTreeWalker();
        void get_ControlViewWalker();
        void get_ContentViewWalker();
        void get_RawViewWalker();
        int get_RawViewCondition(out IUIAutomationCondition condition);
        int get_ControlViewCondition(out IUIAutomationCondition condition);
        int get_ContentViewCondition(out IUIAutomationCondition condition);
        void CreateCacheRequest();
        int CreateTrueCondition(out IUIAutomationCondition newCondition);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
    private interface IUIAutomationCondition
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
    private interface IUIAutomationElementArray
    {
        int get_Length(out int length);
        int GetElement(int index, out IUIAutomationElement element);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        int FindFirst(int scope, IUIAutomationCondition condition, out IUIAutomationElement found);
        int FindAll(int scope, IUIAutomationCondition condition, out IUIAutomationElementArray found);
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        int GetCurrentPropertyValue(int propertyId, out object retVal);
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        int GetCurrentPatternAs();
        void GetCachedPatternAs();
        int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object patternObject);
        void GetCachedPattern();
        void GetCachedParent();
        void GetCachedChildren();
        int get_CurrentProcessId(out int retVal);
        int get_CurrentControlType(out int retVal);
        void get_CurrentLocalizedControlType();
        int get_CurrentName([MarshalAs(UnmanagedType.BStr)] out string retVal);
        void get_CurrentAcceleratorKey();
        void get_CurrentAccessKey();
        void get_CurrentHasKeyboardFocus();
        void get_CurrentIsKeyboardFocusable();
        int get_CurrentIsEnabled(out int retVal);
        int get_CurrentAutomationId([MarshalAs(UnmanagedType.BStr)] out string retVal);
        int get_CurrentClassName([MarshalAs(UnmanagedType.BStr)] out string retVal);
        int get_CurrentHelpText([MarshalAs(UnmanagedType.BStr)] out string retVal);
        void get_CurrentCulture();
        void get_CurrentIsControlElement();
        void get_CurrentIsContentElement();
        void get_CurrentIsPassword();
        void get_CurrentNativeWindowHandle();
        void get_CurrentItemType();
        int get_CurrentIsOffscreen(out int retVal);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
    private interface IUIAutomationInvokePattern
    {
        int Invoke();
    }
}
