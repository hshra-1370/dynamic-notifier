using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NotchIsland.App.Interop;
using NotchIsland.App.Services;
using WinRT;

namespace NotchIsland.App;

public static class Program
{
    private const string MutexName = "Local\\NotchIsland_SingleInstance_Mutex";

    [STAThread]
    public static int Main(string[] args)
    {
        if (NotchCliRunner.IsCliInvocation(args))
        {
            return NotchCliRunner.Run(args);
        }

        var previewOutDir = ParsePreviewArg(args);
        if (previewOutDir is null)
        {
            using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (!createdNew)
            {
                TryWakeExistingInstance();
                return 0;
            }

            StartApp(previewOutDir: null);
            return 0;
        }

        StartApp(previewOutDir);
        return 0;
    }

    private static void StartApp(string? previewOutDir)
    {
        ComWrappersSupport.InitializeComWrappers();

        Application.Start(_p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(previewOutDir);
        });
    }

    private static string? ParsePreviewArg(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--render-previews", StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static void TryWakeExistingInstance()
    {
        // Broadcast custom message so existing island opens/surfaces cleanly if launched twice.
        var hwndBroadcast = new IntPtr(0xFFFF);
        Win32Native.PostMessageW(hwndBroadcast, GlobalHotkeyManager.WakeMessageId, IntPtr.Zero, IntPtr.Zero);
    }
}
