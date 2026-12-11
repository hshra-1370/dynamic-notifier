using Microsoft.UI.Xaml.Media;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Services;

/// <summary>
/// Enumerates installed Windows font families for the typography selector.
/// </summary>
public static class SystemFontProvider
{
    private static IReadOnlyList<string>? _cachedFonts;
    private static readonly object CacheLock = new();

    public static IReadOnlyList<string> GetInstalledFontFamilies()
    {
        lock (CacheLock)
        {
            if (_cachedFonts is not null)
            {
                return _cachedFonts;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr hdc = Win32Native.GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    var logFont = new Win32Native.LOGFONTW
                    {
                        lfCharSet = Win32Native.DEFAULT_CHARSET,
                        lfFaceName = string.Empty
                    };

                    Win32Native.EnumFontFamExProc proc = (ref Win32Native.LOGFONTW lf, IntPtr _, uint _, IntPtr _) =>
                    {
                        string name = lf.lfFaceName?.Trim() ?? string.Empty;
                        if (!string.IsNullOrEmpty(name) && !name.StartsWith('@'))
                        {
                            seen.Add(name);
                        }
                        return 1;
                    };

                    Win32Native.EnumFontFamiliesExW(hdc, ref logFont, proc, IntPtr.Zero, 0);
                    GC.KeepAlive(proc);
                }
                finally
                {
                    Win32Native.ReleaseDC(IntPtr.Zero, hdc);
                }
            }

            seen.Remove(IslandSettings.DefaultFontFamily);

            var result = new List<string>(seen.Count + 1)
            {
                IslandSettings.DefaultFontFamily
            };
            result.AddRange(seen.OrderBy(static n => n, StringComparer.CurrentCultureIgnoreCase));

            _cachedFonts = result;
            return _cachedFonts;
        }
    }

    public static FontFamily CreateFontFamily(string? familyName)
    {
        string resolved = string.IsNullOrWhiteSpace(familyName)
            ? IslandSettings.DefaultFontFamily
            : familyName.Trim();
        return new FontFamily(resolved);
    }
}
