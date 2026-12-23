// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PowerHz
{
    internal static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
        const int ASFW_ANY = -1;

        // Command line:
        //   (none)              start (or bring up the running copy) and open the settings window
        //   --background        start in the tray only – used by the "Start with Windows" entry
        //   --selftest <dir>    run built-in checks, write results to <dir> and exit (used by CI)
        //   --test-power <file> CI only: take the power source from <file> (test machines have no battery)
        [STAThread]
        static int Main(string[] args)
        {
            bool Has(string a) => args.Any(x => x.Equals(a, StringComparison.OrdinalIgnoreCase));

            if (Has("--selftest"))
            {
                int i = Array.FindIndex(args, x => x.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
                string dir = i + 1 < args.Length ? args[i + 1] : ".";
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                return SelfTest.Run(dir);
            }

            bool background = Has(Settings.BackgroundArg);
            int tp = Array.FindIndex(args, x => x.Equals("--test-power", StringComparison.OrdinalIgnoreCase));
            string testPower = tp >= 0 && tp + 1 < args.Length ? args[tp + 1] : null;

            using (var mutex = new Mutex(true, AppInfo.MutexName, out bool isNew))
            {
                if (!isNew)
                {
                    if (background) return 0;   // already running; nothing to show
                    // Ask the running copy to open its window, and let it come to the front
                    try
                    {
                        AllowSetForegroundWindow(ASFW_ANY);
                        using (var ev = EventWaitHandle.OpenExisting(TrayApp.ShowMenuEventName)) ev.Set();
                    }
                    catch
                    {
                        MessageBox.Show(AppInfo.Name + " is already running.\nLook for its icon in the system tray.",
                            AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // An unexpected error shouldn't take the app down or pop up a .NET error box:
                // note it in %TEMP%\PowerHz-errors.log and carry on
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => LogError(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);

                NotificationIdentity.Register();
                TrayApp app;
                try { app = new TrayApp(background, testPower); }
                catch (Exception ex)
                {
                    // Starting up failed (outside the message loop, so nothing else would catch it)
                    LogError(ex);
                    MessageBox.Show(AppInfo.Name + " couldn't start:\n" + ex.Message +
                                    "\n\nDetails were saved to " + ErrorLogPath, AppInfo.Name,
                                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                Application.Run(app);
            }
            return 0;
        }

        /// <summary>
        /// The name and small icon at the top of the app's notifications. Without this, Windows invents an
        /// identity for the tray icon and keeps the first icon it ever saw there, for good: "60" on every
        /// notification for anyone who used 1.3.0 or earlier.
        /// </summary>
        static class NotificationIdentity
        {
            [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

            /// <summary>Must run before the tray icon or any window is made. Needs app.ico next to the app (the installer puts it there).</summary>
            public static void Register()
            {
                try
                {
                    string icon = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "app.ico");
                    if (!System.IO.File.Exists(icon)) return;   // a bare copy of the exe: as before
                    using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppInfo.NotificationId))
                    {
                        if (k.GetValue("DisplayName") as string != AppInfo.Name) k.SetValue("DisplayName", AppInfo.Name);
                        if (k.GetValue("IconUri") as string != icon) k.SetValue("IconUri", icon);
                    }
                    int hr = SetCurrentProcessExplicitAppUserModelID(AppInfo.NotificationId);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                }
                catch (Exception ex) { LogError(ex); }
            }
        }

        internal static string ErrorLogPath => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PowerHz-errors.log");

        internal static void LogError(Exception ex)
        {
            if (ex == null) return;
            try
            {
                var path = ErrorLogPath;
                var info = new System.IO.FileInfo(path);
                if (info.Exists && info.Length > 256 * 1024) info.Delete();   // keep it small
                System.IO.File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {AppInfo.Name} {AppInfo.Version}\r\n{ex}\r\n\r\n");
            }
            catch { }
        }
    }
}
