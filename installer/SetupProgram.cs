using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("DynamicNotifier Setup")]
[assembly: AssemblyDescription("Standalone installer for DynamicNotifier 1.1.0 by Ruyin Technical Team")]
[assembly: AssemblyCompany("Ruyin")]
[assembly: AssemblyProduct("DynamicNotifier")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace DynamicNotifier.Setup
{
    internal static class Program
    {
        internal const string AppName = "DynamicNotifier";
        internal const string LegacyAppName = "NotchIsland";
        internal const string AppVersion = "1.1.0";
        internal const string TechnicalTeam = "Ruyin";
        internal const string PayloadResourceName = "DynamicNotifierPayload.zip";
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool extractOnly = false;
            string customDir = null;
            string previewSetupPath = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
                else if (string.Equals(a, "/EXTRACTONLY", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "--extract-only", StringComparison.OrdinalIgnoreCase))
                {
                    extractOnly = true;
                }
                else if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
                {
                    customDir = a.Substring(5).Trim('"');
                }
                else if (string.Equals(a, "--dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    customDir = args[++i].Trim('"');
                }
                else if (a.StartsWith("--preview-setup=", StringComparison.OrdinalIgnoreCase))
                {
                    previewSetupPath = a.Substring("--preview-setup=".Length).Trim('"');
                }
                else if (string.Equals(a, "--preview-setup", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    previewSetupPath = args[++i].Trim('"');
                }
            }

            if (!string.IsNullOrWhiteSpace(previewSetupPath))
            {
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (SetupForm form = new SetupForm(customDir))
                    {
                        form.Opacity = 0;
                        form.ShowInTaskbar = false;
                        form.Show();
                        form.PerformLayout();
                        using (Bitmap bmp = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                            string dir = Path.GetDirectoryName(previewSetupPath);
                            if (!string.IsNullOrEmpty(dir))
                            {
                                Directory.CreateDirectory(dir);
                            }
                            bmp.Save(previewSetupPath, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        form.Close();
                    }
                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            if (silent)
            {
                try
                {
                    string targetDir = string.IsNullOrWhiteSpace(customDir) ? GetDefaultInstallDir() : customDir;
                    InstallEngine.Install(
                        targetDir,
                        createStartMenuShortcut: !extractOnly,
                        createDesktopShortcut: false,
                        enableStartup: IsStartupCurrentlyEnabled(),
                        launchAfterInstall: !extractOnly,
                        registerUninstall: !extractOnly,
                        stopRunningInstance: !extractOnly,
                        onProgress: null);
                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(customDir));
            return 0;
        }

        internal static string GetDefaultInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Programs", AppName);
        }

        internal static string GetLegacyInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Programs", LegacyAppName);
        }

        internal static bool IsStartupCurrentlyEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName);
                    if (val != null && !string.IsNullOrWhiteSpace(val.ToString()))
                    {
                        return true;
                    }
                    object legacyVal = key.GetValue(LegacyAppName);
                    return legacyVal != null && !string.IsNullOrWhiteSpace(legacyVal.ToString());
                }
            }
            catch
            {
                return false;
            }
        }
    }

    internal static class InstallEngine
    {
        private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DynamicNotifier";
        private const string LegacyUninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NotchIsland";
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string InstallManifestFileName = ".dynamicnotifier-manifest.txt";
        private const string LegacyInstallManifestFileName = ".notchisland-manifest.txt";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        public static void Install(
            string installDir,
            bool createStartMenuShortcut,
            bool createDesktopShortcut,
            bool enableStartup,
            bool launchAfterInstall,
            bool registerUninstall,
            bool stopRunningInstance,
            Action<int, string> onProgress)
        {
            if (string.IsNullOrWhiteSpace(installDir))
            {
                throw new ArgumentException("Install directory cannot be empty.");
            }

            string fullDir = Path.GetFullPath(installDir);
            string fullDirWithSep = fullDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? fullDir
                : fullDir + Path.DirectorySeparatorChar;

            if (stopRunningInstance)
            {
                Report(onProgress, 4, "Stopping any running DynamicNotifier instance...");
                StopRunningInstances();
            }

            Directory.CreateDirectory(fullDir);
            Report(onProgress, 6, "Cleaning previous installation files...");
            CleanPreviousInstall(fullDir, fullDirWithSep);

            if (registerUninstall)
            {
                CleanupLegacyInstallAndShortcuts(fullDir);
            }

            Assembly asm = Assembly.GetExecutingAssembly();
            Stream resStream = asm.GetManifestResourceStream(Program.PayloadResourceName);
            if (resStream == null)
            {
                throw new InvalidOperationException("Embedded application payload was not found.");
            }

            long totalBytes = 0;
            List<string> installedFiles = new List<string>();
            using (resStream)
            using (ZipArchive archive = new ZipArchive(resStream, ZipArchiveMode.Read))
            {
                int totalEntries = Math.Max(1, archive.Entries.Count);
                int processed = 0;

                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    processed++;
                    string relPath = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        string subDir = Path.GetFullPath(Path.Combine(fullDir, relPath));
                        if (!subDir.StartsWith(fullDirWithSep, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(subDir, fullDir, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException("Unsafe archive directory path.");
                        }
                        Directory.CreateDirectory(subDir);
                        continue;
                    }

                    string destPath = Path.GetFullPath(Path.Combine(fullDir, relPath));
                    if (!destPath.StartsWith(fullDirWithSep, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Unsafe archive entry path.");
                    }

                    string parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    WriteEntryWithRetry(entry, destPath);
                    installedFiles.Add(relPath);
                    totalBytes += entry.Length;

                    int pct = 8 + (int)Math.Round(78.0 * processed / totalEntries);
                    if (processed % 8 == 0 || processed == totalEntries)
                    {
                        Report(onProgress, pct, "Installing files (" + processed + " / " + totalEntries + ")...");
                    }
                }
            }

            File.WriteAllLines(Path.Combine(fullDir, InstallManifestFileName), installedFiles.ToArray(), Encoding.UTF8);
            VerifySelfContainedPayload(fullDir);

            string exePath = Path.Combine(fullDir, "DynamicNotifier.exe");
            string iconPath = Path.Combine(fullDir, "Assets", "notchisland.ico");
            string uninstallCmdPath = Path.Combine(fullDir, "Uninstall.cmd");

            Report(onProgress, 90, "Writing uninstaller and shortcuts...");
            WriteUninstallScript(uninstallCmdPath, fullDir);

            string startMenuShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Program.AppName + ".lnk");
            string desktopShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Program.AppName + ".lnk");

            const string shortcutDesc = "DynamicNotifier 1.1.0 - Liquid Glass Dynamic Island & Notifier by Ruyin";
            if (createStartMenuShortcut)
            {
                CreateShortcut(startMenuShortcut, exePath, fullDir, iconPath, shortcutDesc);
            }

            if (createDesktopShortcut)
            {
                CreateShortcut(desktopShortcut, exePath, fullDir, iconPath, shortcutDesc);
            }

            if (registerUninstall)
            {
                RegisterAddRemovePrograms(fullDir, iconPath, uninstallCmdPath, (int)Math.Max(1, totalBytes / 1024));
            }

            UpdateRunKey(exePath, enableStartup);

            try
            {
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
            }

            if (launchAfterInstall && File.Exists(exePath))
            {
                Report(onProgress, 97, "Launching DynamicNotifier...");
                ProcessStartInfo psi = new ProcessStartInfo(exePath);
                psi.WorkingDirectory = fullDir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }

            Report(onProgress, 100, "Installation complete.");
        }

        private static void CleanupLegacyInstallAndShortcuts(string currentFullDir)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(LegacyUninstallRegKey, false);
            }
            catch
            {
            }

            try
            {
                string startMenuLegacy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Program.LegacyAppName + ".lnk");
                string desktopLegacy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Program.LegacyAppName + ".lnk");
                if (File.Exists(startMenuLegacy)) DeleteFileWithRetry(startMenuLegacy);
                if (File.Exists(desktopLegacy)) DeleteFileWithRetry(desktopLegacy);
            }
            catch
            {
            }

            try
            {
                string legacyDir = Path.GetFullPath(Program.GetLegacyInstallDir());
                if (!string.Equals(legacyDir, currentFullDir, StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(legacyDir) &&
                    (File.Exists(Path.Combine(legacyDir, "NotchIsland.exe")) ||
                     File.Exists(Path.Combine(legacyDir, LegacyInstallManifestFileName))))
                {
                    DeleteDirectoryWithRetry(legacyDir);
                }
            }
            catch
            {
            }
        }

        private static void CleanPreviousInstall(string fullDir, string fullDirWithSep)
        {
            string[] manifests = new string[] { InstallManifestFileName, LegacyInstallManifestFileName };
            for (int m = 0; m < manifests.Length; m++)
            {
                string manifestPath = Path.Combine(fullDir, manifests[m]);
                if (File.Exists(manifestPath))
                {
                    string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string rel = lines[i].Trim();
                        if (string.IsNullOrEmpty(rel))
                        {
                            continue;
                        }

                        string target = Path.GetFullPath(Path.Combine(fullDir, rel));
                        if (target.StartsWith(fullDirWithSep, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                        {
                            DeleteFileWithRetry(target);
                        }
                    }
                    DeleteFileWithRetry(manifestPath);
                }
            }

            bool looksLikeAppInstall =
                File.Exists(Path.Combine(fullDir, "DynamicNotifier.exe")) ||
                File.Exists(Path.Combine(fullDir, "DynamicNotifier.dll")) ||
                File.Exists(Path.Combine(fullDir, "DynamicNotifier.runtimeconfig.json")) ||
                File.Exists(Path.Combine(fullDir, "NotchIsland.exe")) ||
                File.Exists(Path.Combine(fullDir, "NotchIsland.dll")) ||
                File.Exists(Path.Combine(fullDir, "hostfxr.dll"));

            if (!looksLikeAppInstall)
            {
                return;
            }

            string[] removableExts = new string[] { ".dll", ".exe", ".json", ".pri", ".winmd", ".pdb", ".png", ".cmd" };
            string[] topFiles = Directory.GetFiles(fullDir);
            for (int i = 0; i < topFiles.Length; i++)
            {
                string ext = Path.GetExtension(topFiles[i]);
                for (int j = 0; j < removableExts.Length; j++)
                {
                    if (string.Equals(ext, removableExts[j], StringComparison.OrdinalIgnoreCase))
                    {
                        DeleteFileWithRetry(topFiles[i]);
                        break;
                    }
                }
            }

            string[] knownDirs = new string[] { "Assets", "shared", "host" };
            for (int i = 0; i < knownDirs.Length; i++)
            {
                string dirPath = Path.Combine(fullDir, knownDirs[i]);
                if (Directory.Exists(dirPath))
                {
                    DeleteDirectoryWithRetry(dirPath);
                }
            }

            string[] subDirs = Directory.GetDirectories(fullDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                if (IsSatelliteOrEmptyDir(subDirs[i]))
                {
                    DeleteDirectoryWithRetry(subDirs[i]);
                }
            }
        }

        private static bool IsSatelliteOrEmptyDir(string dirPath)
        {
            string[] files = Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories);
            if (files.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileName(files[i]);
                if (!name.EndsWith(".mui", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static void DeleteFileWithRetry(string path)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.SetAttributes(path, FileAttributes.Normal);
                        File.Delete(path);
                    }
                    return;
                }
                catch (Exception ex)
                {
                    if ((ex is IOException || ex is UnauthorizedAccessException) && attempt < 5)
                    {
                        Thread.Sleep(180);
                        continue;
                    }
                    throw;
                }
            }
        }

        private static void DeleteDirectoryWithRetry(string path)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, true);
                    }
                    return;
                }
                catch (Exception ex)
                {
                    if ((ex is IOException || ex is UnauthorizedAccessException) && attempt < 5)
                    {
                        Thread.Sleep(180);
                        continue;
                    }
                    throw;
                }
            }
        }

        private static void VerifySelfContainedPayload(string fullDir)
        {
            string[] required = new string[]
            {
                "DynamicNotifier.exe",
                "DynamicNotifier.dll",
                "DynamicNotifier.deps.json",
                "DynamicNotifier.runtimeconfig.json",
                "hostfxr.dll",
                "hostpolicy.dll",
                "coreclr.dll",
                "Microsoft.ui.xaml.dll",
                "Microsoft.WindowsAppRuntime.dll"
            };

            for (int i = 0; i < required.Length; i++)
            {
                string p = Path.Combine(fullDir, required[i]);
                if (!File.Exists(p))
                {
                    throw new InvalidOperationException("Self-contained runtime verification failed: missing " + required[i]);
                }
            }

            string runtimeConfig = File.ReadAllText(Path.Combine(fullDir, "DynamicNotifier.runtimeconfig.json"), Encoding.UTF8);
            if (runtimeConfig.IndexOf("\"includedFrameworks\"", StringComparison.Ordinal) < 0 ||
                runtimeConfig.IndexOf("\"framework\"", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("DynamicNotifier.runtimeconfig.json is not configured as self-contained.");
            }
        }

        private static void WriteEntryWithRetry(ZipArchiveEntry entry, string destPath)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    using (Stream src = entry.Open())
                    using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        src.CopyTo(dst);
                    }
                    return;
                }
                catch (Exception ex)
                {
                    if ((ex is IOException || ex is UnauthorizedAccessException) && attempt < 5)
                    {
                        Thread.Sleep(180);
                        continue;
                    }
                    throw;
                }
            }
        }

        private static void StopRunningInstances()
        {
            string[] names = new string[] { Program.AppName, Program.LegacyAppName };
            for (int n = 0; n < names.Length; n++)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(names[n]);
                    for (int i = 0; i < procs.Length; i++)
                    {
                        try
                        {
                            procs[i].Kill();
                            procs[i].WaitForExit(3500);
                        }
                        catch
                        {
                        }
                        finally
                        {
                            procs[i].Dispose();
                        }
                    }
                }
                catch
                {
                }
            }
            Thread.Sleep(250);
        }

        private static void WriteUninstallScript(string uninstallPath, string installDir)
        {
            string psInstallDir = installDir.Replace("'", "''");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("cd /d \"%TEMP%\"");
            sb.AppendLine("taskkill /F /IM DynamicNotifier.exe >nul 2>&1");
            sb.AppendLine("reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v \"DynamicNotifier\" /f >nul 2>&1");
            sb.AppendLine("reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\DynamicNotifier\" /f >nul 2>&1");
            sb.AppendLine("powershell -NoProfile -Command \"" +
                "Get-Process DynamicNotifier -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill(); $_.WaitForExit(3000) } catch {} }; " +
                "$p = [Environment]::GetFolderPath('Programs'); " +
                "$d = [Environment]::GetFolderPath('DesktopDirectory'); " +
                "Remove-Item (Join-Path $p 'DynamicNotifier.lnk'), (Join-Path $d 'DynamicNotifier.lnk') -Force -ErrorAction SilentlyContinue; " +
                "$dir = '" + psInstallDir + "'; " +
                "if (Test-Path $dir) { Get-ChildItem -LiteralPath $dir -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'Uninstall.cmd' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }\"" +
                " >nul 2>&1");
            sb.AppendLine("(goto) 2>nul & rmdir /S /Q \"" + installDir + "\" >nul 2>&1 & exit /b 0");
            File.WriteAllText(uninstallPath, sb.ToString(), new UTF8Encoding(false));
        }

        private static void CreateShortcut(string shortcutPath, string targetExe, string workingDir, string iconPath, string description)
        {
            string folder = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                return;
            }

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });

            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExe });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
            if (File.Exists(iconPath))
            {
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath });
            }
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);

            if (Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }

        private static void RegisterAddRemovePrograms(string installDir, string iconPath, string uninstallCmdPath, int sizeKb)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegKey))
            {
                if (key == null) return;
                key.SetValue("DisplayName", Program.AppName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", Program.AppVersion, RegistryValueKind.String);
                key.SetValue("Publisher", Program.TechnicalTeam, RegistryValueKind.String);
                key.SetValue("Comments", "Liquid Glass Dynamic Island, Media Lyrics, Clipboard History, Quick Controls & AI Agent Hub", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                if (File.Exists(iconPath))
                {
                    key.SetValue("DisplayIcon", iconPath, RegistryValueKind.String);
                }
                key.SetValue("UninstallString", "\"" + uninstallCmdPath + "\"", RegistryValueKind.String);
                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        private static void UpdateRunKey(string exePath, bool enable)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegKey))
            {
                if (key == null) return;
                try
                {
                    key.DeleteValue(Program.LegacyAppName, false);
                }
                catch
                {
                }

                if (enable)
                {
                    key.SetValue(Program.AppName, "\"" + exePath + "\"", RegistryValueKind.String);
                }
                else
                {
                    try
                    {
                        key.DeleteValue(Program.AppName, false);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static void Report(Action<int, string> onProgress, int pct, string msg)
        {
            if (onProgress != null)
            {
                onProgress(pct, msg);
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Button _browseButton;
        private readonly CheckBox _startMenuCheck;
        private readonly CheckBox _desktopCheck;
        private readonly CheckBox _startupCheck;
        private readonly CheckBox _launchCheck;
        private readonly ProgressBar _progressBar;
        private readonly Label _statusLabel;
        private readonly Button _installButton;
        private readonly Button _cancelButton;
        private bool _isInstalling;
        private bool _isCompleted;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public SetupForm(string initialDir)
        {
            Text = Program.AppName + " " + Program.AppVersion + " Setup — " + Program.TechnicalTeam;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 560);
            BackColor = Color.FromArgb(13, 15, 22);
            ForeColor = Color.FromArgb(245, 246, 250);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            int dark = 1;
            try
            {
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch
            {
            }

            PictureBox iconBox = new PictureBox();
            iconBox.Location = new Point(26, 20);
            iconBox.Size = new Size(46, 46);
            iconBox.SizeMode = PictureBoxSizeMode.Zoom;
            if (Icon != null)
            {
                iconBox.Image = Icon.ToBitmap();
            }

            Label titleLabel = new Label();
            titleLabel.Text = Program.AppName + " " + Program.AppVersion;
            titleLabel.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
            titleLabel.ForeColor = Color.White;
            titleLabel.UseMnemonic = false;
            titleLabel.AutoSize = true;
            titleLabel.Location = new Point(84, 17);

            Label teamBadgeLabel = new Label();
            teamBadgeLabel.Text = "Technical Team: " + Program.TechnicalTeam + "   •   Windows 10 / 11 (x64 Standalone)";
            teamBadgeLabel.Font = new Font("Segoe UI", 9.0f, FontStyle.Bold);
            teamBadgeLabel.ForeColor = Color.FromArgb(125, 211, 252);
            teamBadgeLabel.UseMnemonic = false;
            teamBadgeLabel.AutoSize = true;
            teamBadgeLabel.Location = new Point(86, 47);

            Panel overviewCard = new Panel();
            overviewCard.Location = new Point(26, 78);
            overviewCard.Size = new Size(548, 172);
            overviewCard.BackColor = Color.FromArgb(20, 24, 34);
            overviewCard.Paint += delegate(object s, PaintEventArgs pe)
            {
                Graphics g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rect = new Rectangle(0, 0, overviewCard.Width - 1, overviewCard.Height - 1);
                using (Pen borderPen = new Pen(Color.FromArgb(52, 62, 86), 1f))
                {
                    g.DrawRectangle(borderPen, rect);
                }
                using (LinearGradientBrush topAccent = new LinearGradientBrush(
                    new Point(0, 0),
                    new Point(overviewCard.Width, 0),
                    Color.FromArgb(180, 125, 211, 252),
                    Color.FromArgb(140, 192, 132, 252)))
                {
                    g.FillRectangle(topAccent, new Rectangle(1, 1, overviewCard.Width - 2, 2));
                }
            };

            Label aboutHeading = new Label();
            aboutHeading.Text = "About " + Program.AppName + "  —  How It Works";
            aboutHeading.Font = new Font("Segoe UI", 9.6f, FontStyle.Bold);
            aboutHeading.ForeColor = Color.FromArgb(245, 248, 255);
            aboutHeading.UseMnemonic = false;
            aboutHeading.AutoSize = true;
            aboutHeading.Location = new Point(14, 11);

            Label aboutBody = new Label();
            aboutBody.Text =
                "Interactive Liquid Glass Dynamic Island & curved notch docked at the top edge of Windows:\n" +
                "• Media & Lyrics: Syncs with Spotify, browsers & SMTC players plus live LRCLIB lyrics.\n" +
                "• Controls & Privacy: Custom Volume/Brightness sliders, quick toggles, OSD alerts & cam/mic dots.\n" +
                "• Clipboard, Wallpaper & Dev API: Encrypted DPAPI vault, HDR video wallpaper (Hue/RGB) & CLI bridge.";
            aboutBody.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            aboutBody.ForeColor = Color.FromArgb(196, 204, 222);
            aboutBody.UseMnemonic = false;
            aboutBody.AutoSize = false;
            aboutBody.Size = new Size(520, 132);
            aboutBody.Location = new Point(14, 34);

            overviewCard.Controls.Add(aboutHeading);
            overviewCard.Controls.Add(aboutBody);

            Label pathHeading = new Label();
            pathHeading.Text = "Install Location";
            pathHeading.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            pathHeading.ForeColor = Color.FromArgb(228, 231, 240);
            pathHeading.AutoSize = true;
            pathHeading.Location = new Point(26, 264);

            _pathBox = new TextBox();
            _pathBox.Text = string.IsNullOrWhiteSpace(initialDir) ? Program.GetDefaultInstallDir() : initialDir;
            _pathBox.Location = new Point(26, 288);
            _pathBox.Size = new Size(454, 27);
            _pathBox.BackColor = Color.FromArgb(24, 27, 35);
            _pathBox.ForeColor = Color.White;
            _pathBox.BorderStyle = BorderStyle.FixedSingle;

            _browseButton = new Button();
            _browseButton.Text = "Browse...";
            _browseButton.Location = new Point(488, 287);
            _browseButton.Size = new Size(86, 28);
            _browseButton.FlatStyle = FlatStyle.Flat;
            _browseButton.BackColor = Color.FromArgb(35, 39, 50);
            _browseButton.ForeColor = Color.White;
            _browseButton.FlatAppearance.BorderColor = Color.FromArgb(62, 68, 84);
            _browseButton.Click += OnBrowseClicked;

            _startMenuCheck = CreateCheckBox("Create Start Menu shortcut", true, 26, 330);
            _desktopCheck = CreateCheckBox("Create Desktop shortcut", true, 26, 358);
            _startupCheck = CreateCheckBox("Start DynamicNotifier automatically with Windows", Program.IsStartupCurrentlyEnabled(), 26, 386);
            _launchCheck = CreateCheckBox("Launch DynamicNotifier after setup finishes", true, 26, 414);

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(26, 454);
            _progressBar.Size = new Size(548, 12);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 100;

            _statusLabel = new Label();
            _statusLabel.Text = "Ready to install standalone self-contained package (no extra runtime needed).";
            _statusLabel.ForeColor = Color.FromArgb(165, 174, 192);
            _statusLabel.Font = new Font("Segoe UI", 8.6f, FontStyle.Regular);
            _statusLabel.UseMnemonic = false;
            _statusLabel.Location = new Point(26, 473);
            _statusLabel.Size = new Size(548, 22);

            Label footerTeamLabel = new Label();
            footerTeamLabel.Text = "Technical Team: " + Program.TechnicalTeam + "  •  DynamicNotifier v" + Program.AppVersion;
            footerTeamLabel.ForeColor = Color.FromArgb(130, 140, 162);
            footerTeamLabel.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            footerTeamLabel.UseMnemonic = false;
            footerTeamLabel.AutoSize = true;
            footerTeamLabel.Location = new Point(26, 512);

            _installButton = new Button();
            _installButton.Text = Directory.Exists(_pathBox.Text) ? "Install / Update" : "Install";
            _installButton.Location = new Point(372, 504);
            _installButton.Size = new Size(116, 32);
            _installButton.FlatStyle = FlatStyle.Flat;
            _installButton.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _installButton.BackColor = Color.FromArgb(240, 237, 231);
            _installButton.ForeColor = Color.FromArgb(16, 18, 24);
            _installButton.FlatAppearance.BorderSize = 0;
            _installButton.Click += OnInstallClicked;

            _cancelButton = new Button();
            _cancelButton.Text = "Cancel";
            _cancelButton.Location = new Point(496, 504);
            _cancelButton.Size = new Size(78, 32);
            _cancelButton.FlatStyle = FlatStyle.Flat;
            _cancelButton.BackColor = Color.FromArgb(30, 33, 42);
            _cancelButton.ForeColor = Color.FromArgb(225, 228, 236);
            _cancelButton.FlatAppearance.BorderColor = Color.FromArgb(58, 64, 78);
            _cancelButton.Click += delegate { Close(); };

            Controls.Add(iconBox);
            Controls.Add(titleLabel);
            Controls.Add(teamBadgeLabel);
            Controls.Add(overviewCard);
            Controls.Add(pathHeading);
            Controls.Add(_pathBox);
            Controls.Add(_browseButton);
            Controls.Add(_startMenuCheck);
            Controls.Add(_desktopCheck);
            Controls.Add(_startupCheck);
            Controls.Add(_launchCheck);
            Controls.Add(_progressBar);
            Controls.Add(_statusLabel);
            Controls.Add(footerTeamLabel);
            Controls.Add(_installButton);
            Controls.Add(_cancelButton);
        }

        private CheckBox CreateCheckBox(string text, bool checkedState, int x, int y)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.Checked = checkedState;
            cb.AutoSize = true;
            cb.Location = new Point(x, y);
            cb.ForeColor = Color.FromArgb(228, 232, 240);
            return cb;
        }

        private void OnBrowseClicked(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Choose DynamicNotifier installation folder";
                dlg.SelectedPath = _pathBox.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    string selected = dlg.SelectedPath;
                    if (!selected.EndsWith(Program.AppName, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = Path.Combine(selected, Program.AppName);
                    }
                    _pathBox.Text = selected;
                }
            }
        }

        private async void OnInstallClicked(object sender, EventArgs e)
        {
            if (_isCompleted)
            {
                Close();
                return;
            }

            if (_isInstalling)
            {
                return;
            }

            string targetDir = _pathBox.Text.Trim();
            bool createStart = _startMenuCheck.Checked;
            bool createDesktop = _desktopCheck.Checked;
            bool enableStartup = _startupCheck.Checked;
            bool launchAfter = _launchCheck.Checked;

            _isInstalling = true;
            _installButton.Enabled = false;
            _cancelButton.Enabled = false;
            _browseButton.Enabled = false;
            _pathBox.Enabled = false;
            _startMenuCheck.Enabled = false;
            _desktopCheck.Enabled = false;
            _startupCheck.Enabled = false;
            _launchCheck.Enabled = false;

            try
            {
                await Task.Run(delegate
                {
                    InstallEngine.Install(
                        targetDir,
                        createStart,
                        createDesktop,
                        enableStartup,
                        launchAfter,
                        registerUninstall: true,
                        stopRunningInstance: true,
                        onProgress: delegate(int pct, string msg)
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                _progressBar.Value = Math.Max(0, Math.Min(100, pct));
                                _statusLabel.Text = msg;
                            });
                        });
                });

                _isCompleted = true;
                _progressBar.Value = 100;
                _statusLabel.Text = "Installed successfully to " + targetDir;
                _statusLabel.ForeColor = Color.FromArgb(110, 231, 183);
                _installButton.Text = "Finish";
                _installButton.Enabled = true;
            }
            catch (Exception ex)
            {
                _statusLabel.Text = "Install failed: " + ex.Message;
                _statusLabel.ForeColor = Color.FromArgb(252, 165, 165);
                _installButton.Enabled = true;
                _cancelButton.Enabled = true;
                _browseButton.Enabled = true;
                _pathBox.Enabled = true;
                _startMenuCheck.Enabled = true;
                _desktopCheck.Enabled = true;
                _startupCheck.Enabled = true;
                _launchCheck.Enabled = true;
            }
            finally
            {
                _isInstalling = false;
            }
        }
    }
}
