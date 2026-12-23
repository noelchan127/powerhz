// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PowerHz
{
    /// <summary>
    /// The settings window. Created only when opened and disposed when closed, so it costs nothing
    /// while the app sits in the tray. Every change applies immediately (no Save button).
    /// </summary>
    internal sealed class SettingsForm : Form
    {
        readonly IAppHost _host;
        float _sim;                          // >1 only in --selftest, to preview high-DPI layout
        readonly Panel _tabs = new Panel();
        readonly PageTab _settingsTab = new PageTab("Settings"), _aboutTab = new PageTab("About");
        readonly Page _settingsPage = new Page(), _aboutPage = new Page { Visible = false };
        readonly CardRow _power, _colours;
        readonly Card _general;
        readonly Switch _enabled, _startup, _notify;
        readonly DropDown _themeChoice;
        readonly PushButton _copy = new PushButton { Text = "Copy" };
        readonly Timer _copyReset = new Timer { Interval = 3000 };   // "Copied ✓" back to "Copy"
        readonly Dictionary<string, DisplayRow> _rows = new Dictionary<string, DisplayRow>(StringComparer.OrdinalIgnoreCase);
        CardFonts _fonts;
        float _fontScale;
        Theme _theme;
        Icon _icon;
        Image _logo;
        bool _loading;

        const int PageWidth = 440;           // at 100% scaling

        sealed class DisplayRow
        {
            public Card Card;
            public Switch Managed;
            public DropDown AC, Battery;
            public CardRow Head, ACRow, BatteryRow;
            public string Title;
            public List<int> Rates;   // what the drop-downs offer
            public string Dynamic = "";   // …plus these Dynamic top rates ("" = none), e.g. "240,120"
        }

        sealed class RateItem
        {
            public int Hz;
            public bool Dynamic;
            public override string ToString() => Dynamic ? $"Dynamic ({Hz} Hz)" : Hz + " Hz";
        }

        public SettingsForm(IAppHost host, bool about = false, float simulateScale = 1f)
        {
            _host = host;
            _sim = simulateScale;

            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;   // laid out by FitPages for the monitor's scaling
            Text = AppInfo.Name;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            try { _icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = _icon; } catch { }

            // ---------- Page names ----------
            _tabs.Controls.Add(_settingsTab);
            _tabs.Controls.Add(_aboutTab);
            _tabs.TabIndex = 0;
            _settingsTab.Checked = true;
            _settingsTab.CheckedChanged += (s, e) =>
            {
                _settingsPage.Visible = _settingsTab.Checked;
                _aboutPage.Visible = !_settingsTab.Checked;
            };

            // ---------- Settings ----------
            _enabled = new Switch("Switch refresh rates automatically");
            _enabled.CheckedChanged += (s, e) => { if (!_loading) _host.SetEnabled(_enabled.Checked); };
            var main = new Card();
            _power = main.Add(new CardRow { Title = Words(_enabled.Text), Sub = Words(""), Right = _enabled, Strong = true });
            AddCard(_settingsPage, main);

            _startup = new Switch("Start with Windows");
            _startup.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _host.StartupEnabled = _startup.Checked;   // reports a failure itself
                RefreshState();
            };
            _notify = new Switch("Show notifications when the rate changes");
            _notify.CheckedChanged += (s, e) => { if (!_loading) _host.SetNotifications(_notify.Checked); };
            _themeChoice = new DropDown("Colours");
            _themeChoice.Items.AddRange(new object[] { "Same as Windows", "Light", "Dark" });   // in AppTheme's order
            _themeChoice.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                _host.SetTheme((AppTheme)_themeChoice.SelectedIndex);
                ApplyTheme();
            };
            _general = new Card();
            _general.Add(new CardRow { Title = Words(_startup.Text), Right = _startup });
            _general.Add(new CardRow { Title = Words(_notify.Text), Right = _notify });
            _colours = _general.Add(new CardRow { Title = Words("Colours"), Sub = Words(""), Right = _themeChoice });
            AddCard(_settingsPage, _general);
            _settingsPage.Hint.Text = "Closing this window keeps " + AppInfo.Name + " running in the system tray. " +
                                      "To quit, right-click the tray icon and choose Exit.";

            // ---------- About ----------
            try
            {
                using (var file = typeof(SettingsForm).Assembly.GetManifestResourceStream("app.ico"))
                using (var big = new Icon(file, 128, 128)) _logo = big.ToBitmap();
            }
            catch { _logo = _icon?.ToBitmap(); }
            var app = new Card();
            app.Add(new CardRow
            {
                Title = Words(AppInfo.Name), Large = true, Picture = _logo,
                Sub = Words("Version " + AppInfo.Version + " · formerly " + AppInfo.FormerName + "\n" + AppInfo.Copyright),
            });
            app.Add(new CardRow { Title = Link("Made by ", AppInfo.Author, AppInfo.AuthorUrl) });
            app.Add(new CardRow { Title = Link("More apps: ", "noelchan127.github.io", AppInfo.HomeUrl), Tight = true });
            AddCard(_aboutPage, app);

            var licence = new Card();
            // The licence installed next to the app opens without internet; otherwise the copy on GitHub
            string localLicense = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "LICENSE.txt");
            licence.Add(new CardRow
            {
                Title = Link("Licence: ", AppInfo.License, System.IO.File.Exists(localLicense) ? localLicense : AppInfo.LicenseUrl),
                Sub = Words("Free, open-source software provided without any warranty. You may share and modify it under the licence terms."),
            });
            AddCard(_aboutPage, licence);

            var help = new Card();
            help.Add(new CardRow { Title = Link("Updates: ", "download the latest version", AppInfo.ReleasesUrl) });
            help.Add(new CardRow { Title = Link("Source code: ", "GitHub", AppInfo.RepoUrl), Tight = true });
            help.Add(new CardRow { Title = Link("Problem or idea? ", "Report it on GitHub", AppInfo.IssuesUrl), Tight = true });
            help.Add(new CardRow { Title = Link("Security problem? ", "Report it privately", AppInfo.SecurityUrl), Tight = true });
            help.Add(new CardRow
            {
                Title = Words("Copy system info"), Right = _copy,
                Sub = Words("Paste this into your report so I can see your display setup."),
            });
            _copy.AccessibleName = "Copy system info";
            _copy.Click += (s, e) =>
            {
                Cursor = Cursors.WaitCursor;
                try { Clipboard.SetText(DiagnosticText(_host, this)); _copy.Text = "Copied ✓"; }
                catch { _copy.Text = "Couldn't copy"; }
                finally { Cursor = Cursors.Default; }
                // Back to normal after a few seconds, so copying again shows it worked again
                _copyReset.Stop();
                _copyReset.Start();
            };
            _copyReset.Tick += (s, e) => { _copyReset.Stop(); _copy.Text = "Copy"; };
            AddCard(_aboutPage, help);
            _aboutPage.Hint.Text = "The app never connects to the internet. Links open in your browser, " +
                                   "and updates are installed by running the new installer.";

            // ---------- Window ----------
            _settingsPage.TabIndex = 1;
            _aboutPage.TabIndex = 2;
            Controls.Add(_tabs);
            Controls.Add(_settingsPage);
            Controls.Add(_aboutPage);

            RebuildDisplays();
            LoadState();
            ApplyTheme();
            FitPages();
            if (about) _aboutTab.Checked = true;
            ResumeLayout(true);
            SystemEvents.UserPreferenceChanged += OnWindowsColours;
        }

        public void ShowAbout(bool about) => (about ? _aboutTab : _settingsTab).Checked = true;

        // ------------------------------------------------------------------ building blocks

        static void AddCard(Page page, Card card)
        {
            page.Cards.Add(card);
            page.Body.Controls.Add(card);
        }

        static Label Words(string text) => new Label { Text = text, UseMnemonic = false };

        static LinkLabel Link(string before, string linkText, string url)
        {
            var l = new LinkLabel { Text = before + linkText, UseMnemonic = false };
            l.Links.Clear();
            l.Links.Add(before.Length, linkText.Length, url);
            l.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true }); } catch { }
            };
            return l;
        }

        // ------------------------------------------------------------------ colours

        void OnWindowsColours(object sender, UserPreferenceChangedEventArgs e)
        {
            // Light/dark, accent colour and contrast themes all arrive as one of these
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color &&
                e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Accessibility) return;
            if (IsDisposed) return;
            ApplyTheme();
            int bottom = Bottom;
            FitPages();   // Windows' text size may have changed
            KeepOnScreen(bottom);
        }

        void ApplyTheme()
        {
            var t = Theme.For(_host.Settings.Theme);
            if (t.Equals(_theme)) return;
            _theme = t;
            _colours.Sub.Text = t.HighContrast ? "Windows' contrast theme is in use" : "";   // …so the choice has no effect now
            BackColor = _tabs.BackColor = t.Back;
            ForeColor = t.Text;
            _settingsTab.SetTheme(t);
            _aboutTab.SetTheme(t);
            _settingsPage.SetTheme(t);
            _aboutPage.SetTheme(t);
            if (IsHandleCreated) t.ApplyToWindow(Handle);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _theme?.ApplyToWindow(Handle);
        }

        // ------------------------------------------------------------------ displays

        void RebuildDisplays()
        {
            foreach (var r in _rows.Values)
            {
                _settingsPage.Cards.Remove(r.Card);
                _settingsPage.Body.Controls.Remove(r.Card);
                r.Card.Dispose();
            }
            _rows.Clear();

            var displays = _host.Displays();
            foreach (var d in displays)
            {
                string key = d.Key, title = BoxTitle(d, displays.Count);
                var row = new DisplayRow { Card = new Card(), Title = title };
                row.Managed = new Switch("Switch this display automatically") { AccessibleName = "Switch " + title + " automatically" };
                row.Managed.CheckedChanged += (s, e) => { if (!_loading) _host.SetManaged(key, row.Managed.Checked); };

                row.AC = new DropDown(title + ", plugged in");
                row.Battery = new DropDown(title + ", on battery");
                var rates = _host.Rates(d);
                row.Rates = rates.ToList();
                row.Dynamic = DynamicOffer(d);
                if (row.Dynamic != "")   // one "Dynamic (n Hz)" per top rate of 120 Hz or more, like Windows Settings
                    foreach (int top in RateTarget.DynamicTops(rates, _host.Settings.Get(d.Key)))
                    {
                        row.AC.Items.Add(new RateItem { Hz = top, Dynamic = true });
                        row.Battery.Items.Add(new RateItem { Hz = top, Dynamic = true });
                    }
                foreach (var hz in rates.OrderByDescending(r => r))
                {
                    row.AC.Items.Add(new RateItem { Hz = hz });
                    row.Battery.Items.Add(new RateItem { Hz = hz });
                }
                row.AC.SelectedIndexChanged += (s, e) => { if (!_loading && row.AC.SelectedItem is RateItem r) _host.SetRate(key, true, r.Hz, r.Dynamic); };
                row.Battery.SelectedIndexChanged += (s, e) => { if (!_loading && row.Battery.SelectedItem is RateItem r) _host.SetRate(key, false, r.Hz, r.Dynamic); };

                row.Head = row.Card.Add(new CardRow { Title = Words(title), Sub = Words(""), Right = row.Managed, Strong = true });
                row.ACRow = row.Card.Add(new CardRow { Title = Words("Plugged in"), Right = row.AC });
                row.BatteryRow = row.Card.Add(new CardRow { Title = Words("On battery"), Right = row.Battery });
                if (_theme != null) row.Card.SetTheme(_theme);
                _settingsPage.Cards.Insert(_settingsPage.Cards.Count - 1, row.Card);   // before the general settings
                _settingsPage.Body.Controls.Add(row.Card);
                _rows[key] = row;
            }
        }

        /// <summary>The Dynamic top rates offered for a display, e.g. "240,120"; "" for none.</summary>
        string DynamicOffer(DisplayInfo d)
        {
            var rates = _host.Rates(d);
            return rates.Count > 0 && _host.DrrSupported(d)
                ? string.Join(",", RateTarget.DynamicTops(rates, _host.Settings.Get(d.Key))) : "";
        }

        static string BoxTitle(DisplayInfo d, int count) => d.Name + (d.IsPrimary && count > 1 ? "  (primary)" : "");

        void LoadState()
        {
            _loading = true;
            try
            {
                var s = _host.Settings;
                bool ac = _host.OnAC;
                _power.Sub.Text = "Power: " + AppInfo.StateName(ac) + (_rows.Count == 0 ? " · no displays found" : "");
                _enabled.Checked = s.Enabled;
                _notify.Checked = s.Notifications;
                bool startup = false;
                try { startup = _host.StartupEnabled; } catch { }
                _startup.Checked = startup;
                if (!_themeChoice.DroppedDown) _themeChoice.SelectedIndex = (int)s.Theme;

                foreach (var d in _host.Displays())
                {
                    if (!_rows.TryGetValue(d.Key, out var row)) continue;
                    var ds = s.Get(d.Key);
                    bool managed = ds != null && ds.Managed;
                    row.Managed.Checked = managed;
                    bool hasRates = row.AC.Items.Count > 0;
                    // Rates can be chosen while auto-switch is off, ready for when it's turned on
                    row.AC.Enabled = row.Battery.Enabled = hasRates;
                    bool drr = row.Dynamic != "";
                    if (!row.AC.DroppedDown) Select(row.AC, RateTarget.For(ds, true, row.Rates, drr));
                    if (!row.Battery.DroppedDown) Select(row.Battery, RateTarget.For(ds, false, row.Rates, drr));
                    row.ACRow.Strong = managed && ac;   // the power state in use now stands out
                    row.BatteryRow.Strong = managed && !ac;
                    row.ACRow.Hidden = row.BatteryRow.Hidden = !managed;   // one line until it's switched on

                    var target = RateTarget.For(ds, ac, row.Rates, drr);
                    string state = !hasRates ? "no refresh rates reported by the driver"
                                 : !managed ? "not switched"
                                 : !s.Enabled ? "auto-switch is off"
                                 : target.Hz > 0 && !target.IsMet(d)
                                     ? $"changed outside this app; {target.Text} at the next plug-in or unplug"
                                 : "using the " + (ac ? "plugged-in" : "battery") + " rate";
                    string now = d.DrrOn ? $"Dynamic {d.ShownHz} Hz" : $"{d.CurrentHz} Hz";
                    row.Head.Sub.Text = $"Now {now} at {d.Width} × {d.Height} · {state}";
                }
            }
            finally { _loading = false; }
        }

        static void Select(ComboBox c, RateTarget t)
        {
            var items = c.Items.Cast<RateItem>().ToList();
            int i = t.Hz <= 0 ? -1 : items.FindIndex(x => x.Dynamic == t.Dynamic && x.Hz == t.Hz);
            if (c.SelectedIndex != i) c.SelectedIndex = i;
        }

        /// <summary>Called by the app after power, display or setting changes.</summary>
        public void RefreshState()
        {
            if (IsDisposed) return;
            var displays = _host.Displays();
            // Rebuild if displays came or went, a name changed, or a display's rate list changed
            // (resolution changed, or a driver that had no rates has reported them since)
            bool sameDisplays = displays.Count == _rows.Count && displays.All(d => _rows.ContainsKey(d.Key)) &&
                                displays.All(d => _rows[d.Key].Title == BoxTitle(d, displays.Count) &&
                                                  _rows[d.Key].Rates.SequenceEqual(_host.Rates(d)) &&
                                                  _rows[d.Key].Dynamic == DynamicOffer(d));
            SuspendLayout();
            if (!sameDisplays) RebuildDisplays();
            LoadState();
            ApplyTheme();
            int bottom = Bottom;
            FitPages();   // a longer status line wraps; nothing moves if the size is the same
            ResumeLayout(true);
            KeepOnScreen(bottom);
        }

        // Grown (a display switched on or plugged in, larger text): moved rather than left hanging off the screen
        void KeepOnScreen(int bottomBefore)
        {
            if (Bottom <= bottomBefore || WindowState != FormWindowState.Normal) return;
            var area = Screen.FromControl(this).WorkingArea;
            if (bottomBefore <= area.Bottom && Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            if (Right > area.Right && Left > area.Left) Left = Math.Max(area.Left, area.Right - Width);
        }

        /// <summary>For --selftest: as if moved to a monitor with another scaling.</summary>
        internal void PreviewScale(float scale) { _sim = scale; FitPages(); }

        /// <summary>Lays out both pages for the monitor's scaling and sizes the window to the taller one.</summary>
        void FitPages()
        {
            var screen = IsHandleCreated ? Screen.FromHandle(Handle) : Screen.FromPoint(Cursor.Position);
            // Windows' text size enlarges the whole window, as far as the screen allows
            float s = Math.Min(Scale100() * Theme.TextScale(), Math.Max(Scale100(), screen.WorkingArea.Width / (PageWidth + 60f)));
            int S(float v) => (int)Math.Round(v * s);
            var old = _fonts;
            if (_fonts == null || _fontScale != s) 
            {
                using (var windows = SystemFonts.MessageBoxFont) _fonts = new CardFonts(windows.FontFamily, s);
                _fontScale = s;
            }
            Font = _fonts.Body;

            _settingsTab.Font = _aboutTab.Font = _fonts.Body;
            _settingsTab.Fit(s);
            _aboutTab.Fit(s);
            _settingsTab.Location = new Point(S(12), S(2));
            _aboutTab.Location = new Point(_settingsTab.Right + S(4), S(2));
            _tabs.Bounds = new Rectangle(0, 0, S(PageWidth), _settingsTab.Bottom + S(4));

            _settingsPage.Arrange(S(PageWidth), s, _fonts);
            if (old != _fonts) _aboutPage.Arrange(S(PageWidth), s, _fonts);   // its text never changes
            var page = new Size(S(PageWidth), Math.Max(_settingsPage.Body.Height, _aboutPage.Body.Height));

            // With many displays or high scaling the window could be taller than the screen: scroll instead
            int frame = SizeFromClientSize(Size.Empty).Height;
            int max = screen.WorkingArea.Height - frame - _tabs.Height - S(16);
            if (page.Height > max && max > S(100))
            {
                page.Height = max;
                page.Width += SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);
                _tabs.Width = page.Width;
            }
            var place = new Rectangle(new Point(0, _tabs.Height), page);
            if (_settingsPage.Bounds != place) _settingsPage.Bounds = place;
            if (_aboutPage.Bounds != place) _aboutPage.Bounds = place;
            var client = new Size(page.Width, _tabs.Height + page.Height);
            if (ClientSize != client) ClientSize = client;
            if (old != null && old != _fonts) old.Dispose();   // only now that no control uses them
        }

        float Scale100() => DeviceDpi / 96f * _sim;

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            FitPages();
        }

        // Windows reports a new accent colour this way as well, sometimes only this way
        protected override void WndProc(ref Message m)
        {
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x320;
            base.WndProc(ref m);
            if (m.Msg == WM_DWMCOLORIZATIONCOLORCHANGED && !IsDisposed) ApplyTheme();
        }

        // Esc closes the window; Ctrl+Tab goes to the other page
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && !(ActiveControl is ComboBox c && c.DroppedDown)) { Close(); return true; }
            if (keyData == (Keys.Control | Keys.Tab) || keyData == (Keys.Control | Keys.Shift | Keys.Tab))
            {
                ShowAbout(_settingsTab.Checked);
                (_aboutTab.Checked ? _aboutTab : _settingsTab).Focus();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Opened on a monitor with another scaling than the main one: only known now that the window exists
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitPages();
            if (StartPosition != FormStartPosition.CenterScreen) return;
            var area = Screen.FromHandle(Handle).WorkingArea;
            Location = new Point(area.X + (area.Width - Width) / 2, Math.Max(area.Y, area.Y + (area.Height - Height) / 2));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SystemEvents.UserPreferenceChanged -= OnWindowsColours;
            base.Dispose(disposing);
            if (disposing)
            {
                _fonts?.Dispose();
                _icon?.Dispose();
                _logo?.Dispose();
                _copyReset.Dispose();
            }
        }

        // ------------------------------------------------------------------ diagnostics

        /// <summary>Windows 11 still says "Windows 10" in the registry; build 22000 and later is Windows 11.</summary>
        internal static string WindowsName(string productName, string build)
        {
            if (string.IsNullOrEmpty(productName)) return "Windows";
            return int.TryParse(build, out int b) && b >= 22000 && productName.Contains("Windows 10")
                ? productName.Replace("Windows 10", "Windows 11") : productName;
        }

        static string Setting(DisplaySettings ds, bool ac) =>
            ds.Dynamic(ac) ? $"Dynamic ({(ds.DynamicHz(ac) > 0 ? ds.DynamicHz(ac) + " Hz" : "highest")}, else {ds.Hz(ac)} Hz)" : $"{ds.Hz(ac)} Hz";

        /// <summary>
        /// Graphics adapters with their driver version and date, from WMI (Win32_VideoController): drivers
        /// decide what Dynamic refresh rate can do. Waits at most 3 seconds; WMI can be slow to start.
        /// </summary>
        internal static List<string> GraphicsInfo()
        {
            var lines = new List<string>();
            var task = System.Threading.Tasks.Task.Run(() =>
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController"))
                using (var results = q.Get())
                    foreach (System.Management.ManagementObject o in results)
                        using (o)
                        {
                            string date = o["DriverDate"] as string;   // e.g. 20261105000000.000000-000
                            if (date != null && date.Length >= 8) date = $"{date.Substring(0, 4)}-{date.Substring(4, 2)}-{date.Substring(6, 2)}";
                            lines.Add($"Graphics: {o["Name"]}, driver {o["DriverVersion"]}" + (date != null ? $" ({date})" : ""));
                        }
            });
            try
            {
                if (!task.Wait(3000)) return new List<string> { "Graphics: (Windows didn't answer in time)" };
            }
            catch { return new List<string> { "Graphics: (not available)" }; }
            return lines.Count > 0 ? lines : new List<string> { "Graphics: (none reported)" };
        }

        internal static string DiagnosticText(IAppHost host, Control window = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{AppInfo.Name} {AppInfo.Version}");
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string build = k?.GetValue("CurrentBuild") as string;
                    sb.AppendLine($"Windows: {WindowsName(k?.GetValue("ProductName") as string, build)} {k?.GetValue("DisplayVersion")} build {build}.{k?.GetValue("UBR")}");
                }
            }
            catch { sb.AppendLine("Windows: " + Environment.OSVersion); }
            var ps = SystemInformation.PowerStatus;
            sb.AppendLine($"Power: {ps.PowerLineStatus}, battery {ps.BatteryChargeStatus}");
            sb.AppendLine($"Auto-switch: {(host.Settings.Enabled ? "on" : "off")}");
            var look = Theme.For(host.Settings.Theme);
            sb.AppendLine($"Window: {(window == null ? "" : $"scaling {window.DeviceDpi * 100 / 96}%, ")}text size {Theme.TextScale() * 100:0}%, " +
                          $"colours {host.Settings.Theme} ({(look.HighContrast ? "contrast theme" : look.Dark ? "dark" : "light")})");
            foreach (var line in GraphicsInfo()) sb.AppendLine(line);
            foreach (var d in host.Displays())
            {
                var ds = host.Settings.Get(d.Key);
                sb.AppendLine($"- {d.Name} [{d.ShortDeviceName}{(d.IsInternal ? ", built-in" : "")}{(d.IsPrimary ? ", primary" : "")}] " +
                              $"{d.Width}x{d.Height} @ {d.CurrentHz} Hz, tech {d.OutputTech}, id {d.Key}");
                sb.AppendLine($"  rates: {string.Join(", ", host.Rates(d))}");
                bool drr = false;
                try { drr = host.DrrSupported(d); } catch { }
                sb.AppendLine($"  dynamic refresh rate: {(d.DrrOn ? "on" : "off")}, {(drr ? "supported" : "not supported")}; " +
                              $"physical {d.PhysicalHz:0.##} Hz, virtual {d.VirtualHz:0.##} Hz, path flags 0x{d.PathFlags:X}");
                sb.AppendLine(ds == null ? "  settings: none"
                    : $"  settings: {(ds.Managed ? "switched" : "not switched")}, plugged in {Setting(ds, true)}, battery {Setting(ds, false)}" +
                      (ds.DrrKnown ? ", Dynamic known to work" : "") + (ds.DrrRefused ? ", Dynamic refused by Windows" : "") +
                      (ds.DrrRefusedTops.Count > 0 ? $", Dynamic refused at {string.Join("/", ds.DrrRefusedTops)} Hz" : ""));
            }
            if (TrayApp.SwitchLog.Count > 0)
            {
                sb.AppendLine("Last switches:");
                foreach (var line in TrayApp.SwitchLog) sb.AppendLine("  " + line);
            }
            var log = NativeDisplay.DrrLog;
            if (log.Count > 0)
            {
                sb.AppendLine("Dynamic refresh rate log:");
                foreach (var line in log) sb.AppendLine("  " + line);
            }
            return sb.ToString();
        }
    }
}
