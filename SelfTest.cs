// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PowerHz
{
    /// <summary>
    /// "PowerHz.exe --selftest &lt;dir&gt;" – checks the Windows API calls on the real machine,
    /// the settings/migration logic, and the window layout with simulated multi-monitor setups.
    /// Never changes the display mode or the real settings. Writes selftest.txt and PNG previews to &lt;dir&gt;.
    /// </summary>
    internal static class SelfTest
    {
        static StringBuilder _log;
        static int _fails;

        static void Check(bool ok, string what)
        {
            _log.AppendLine((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) _fails++;
        }

        static void Info(string text) => _log.AppendLine("      " + text);

        public static int Run(string dir)
        {
            Directory.CreateDirectory(dir);
            _log = new StringBuilder();
            _fails = 0;
            _log.AppendLine($"{AppInfo.Name} {AppInfo.Version} self-test, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _log.AppendLine("OS: " + Environment.OSVersion + (Environment.Is64BitProcess ? " (64-bit)" : " (32-bit)"));
            _log.AppendLine();

            // Never touch real settings, including ones saved under the app's old name
            string legacy = Settings.LegacyKeyPath;
            Settings.LegacyKeyPath = @"Software\PowerHz-SelfTest-Legacy";
            var steps = new (string name, Action<string> run)[]
            {
                ("Windows display APIs", d => RealDisplays()),
                ("Display IDs", d => KeyAssignment()),
                ("Nearest rate", d => NearestRate()),
                ("Settings & migration", d => SettingsTests()),
                ("Settings from Refresh Rate Switcher", d => LegacyKeyTests()),
                ("Dynamic refresh rate", d => DrrTests()),
                ("Display identity & late rates", d => IdentityTests()),
                ("Power events & retries", d => EventTests()),
                ("Robustness", d => RobustnessTests()),
                ("Display cache", d => CacheTests()),
                ("Colours", d => ThemeTests()),
                ("Tray menu", d => { MenuTests(); MenuPictures(d); }),
                ("Settings window", WindowTests),
            };
            foreach (var (name, run) in steps)
            {
                _log.AppendLine("== " + name);
                try { run(dir); }
                catch (Exception ex) { Check(false, "exception: " + ex); }
                _log.AppendLine();
            }

            Settings.LegacyKeyPath = legacy;
            _log.AppendLine(_fails == 0 ? "ALL PASSED" : $"{_fails} FAILURE(S)");
            File.WriteAllText(Path.Combine(dir, "selftest.txt"), _log.ToString());
            return _fails == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ real hardware

        static void RealDisplays()
        {
            Check(NativeDisplay.StructSizesOk(), "struct sizes " + NativeDisplay.StructSizeReport());
            var sw = Stopwatch.StartNew();
            var displays = NativeDisplay.GetDisplays();
            Info($"GetDisplays took {sw.ElapsedMilliseconds} ms");
            Check(displays.Count > 0, $"found {displays.Count} display(s)");
            Check(displays.Select(d => d.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == displays.Count, "display IDs are unique");
            foreach (var d in displays)
            {
                Info($"{d.ShortDeviceName}: '{d.Name}' id={d.Key} internal={d.IsInternal} primary={d.IsPrimary} " +
                     $"{d.Width}x{d.Height}@{d.CurrentHz} tech={d.OutputTech} edid={d.EdidValid}");
                sw.Restart();
                var rates = NativeDisplay.GetSupportedRates(d.DeviceName);
                Info($"rates [{string.Join(", ", rates)}] in {sw.ElapsedMilliseconds} ms");
                Check(rates.Count > 0, $"{d.ShortDeviceName} reports refresh rates");
                Check(rates.Contains(d.CurrentHz), $"{d.ShortDeviceName} current rate {d.CurrentHz} Hz is in its list");
                Check(NativeDisplay.GetCurrentRate(d.DeviceName) == d.CurrentHz, $"{d.ShortDeviceName} GetCurrentRate matches");
                var t = NativeDisplay.TestRate(d.DeviceName, d.CurrentHz);
                Check(t == null, $"{d.ShortDeviceName} driver accepts its current rate (CDS_TEST){(t == null ? "" : ": " + t)}");
                Check(NativeDisplay.SetRate(d.DeviceName, d.CurrentHz) == null, $"{d.ShortDeviceName} SetRate to the current rate is a no-op");

                // Dynamic refresh rate: read only, plus Windows' dry run (nothing changes)
                Info($"{d.ShortDeviceName} dynamic refresh rate {(d.DrrOn ? "on" : "off")}, physical {d.PhysicalHz:0.###} Hz, " +
                     $"virtual {d.VirtualHz:0.###} Hz, path flags 0x{d.PathFlags:X}");
                if (d.PhysicalHz > 0 && !d.DrrOn)   // 0 = Windows says "unspecified" (e.g. a virtual machine's display)
                    Check(Math.Abs(Math.Round(d.PhysicalHz) - d.CurrentHz) <= 1,
                          $"{d.ShortDeviceName} physical rate from Windows' display configuration ({d.PhysicalHz:0.###} Hz) matches the current rate");
                sw.Restart();
                bool? drr = NativeDisplay.CheckDrrSupport(d.DeviceName, rates.Count > 0 ? rates.Max() : 0);
                Info($"{d.ShortDeviceName} supports dynamic refresh rate: {(drr == null ? "unknown (below 120 Hz)" : drr.ToString())} (asked in {sw.ElapsedMilliseconds} ms)");
                Check(NativeDisplay.GetDisplays().First(x => x.DeviceName == d.DeviceName).CurrentHz == d.CurrentHz && !NativeDisplay.GetDisplays().First(x => x.DeviceName == d.DeviceName).DrrOn == !d.DrrOn,
                      $"{d.ShortDeviceName} the dynamic refresh rate check changed nothing");
            }
            Info($"Windows 11 display flags available: {NativeDisplay.DrrApiAvailable}");
            Info($"physical refresh rates reported for {displays.Count(d => d.PhysicalHz > 0)} of {displays.Count} display(s)");
            foreach (var line in NativeDisplay.DrrLog) Info("log: " + line);
            Check(NativeDisplay.MainDisplay(displays) != null, "a main display is chosen for the tray icon");

            // What one display change cost before and after DisplayCache: before, the tray icon, the
            // settings window and the re-apply listed the displays 7 times and each rate list 3 times
            const int listings = 7, rateLists = 3, rounds = 5;
            sw.Restart();
            for (int n = 0; n < rounds; n++)
            {
                for (int i = 0; i < listings; i++) NativeDisplay.GetDisplays();
                for (int i = 0; i < rateLists; i++) foreach (var d in displays) NativeDisplay.GetSupportedRates(d.DeviceName);
            }
            double before = sw.Elapsed.TotalMilliseconds / rounds;
            sw.Restart();
            for (int n = 0; n < rounds; n++)
            {
                var cache = new DisplayCache(NativeDisplay.GetDisplays, d => NativeDisplay.GetSupportedRates(d.DeviceName));
                for (int i = 0; i < listings; i++) cache.Displays();
                for (int i = 0; i < rateLists; i++) foreach (var d in displays) cache.Rates(d);
            }
            double after = sw.Elapsed.TotalMilliseconds / rounds;
            Info($"queries for one display change: {before:F1} ms uncached, {after:F1} ms with DisplayCache");
            Check(after <= before, "display cache doesn't make a display change slower");
        }

        // ------------------------------------------------------------------ simulated setups

        const string LgPath = @"\\?\DISPLAY#GSM5B7F#5&1a2b3c&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

        // A laptop with its built-in panel, two identical Dell monitors and a monitor without EDID IDs
        static List<DisplayInfo> Laptop() => new List<DisplayInfo>
        {
            new DisplayInfo { DeviceName = @"\\.\DISPLAY1", Name = "Built-in display", IsInternal = true, IsPrimary = true,
                              Width = 2560, Height = 1600, CurrentHz = 165, EdidValid = true, EdidManufacturer = 0xE430, EdidProduct = 0x0A1F, OutputTech = 11 },
            new DisplayInfo { DeviceName = @"\\.\DISPLAY2", Name = "DELL U2723QE", Width = 3840, Height = 2160, CurrentHz = 60,
                              EdidValid = true, EdidManufacturer = 0xAC10, EdidProduct = 0xA0B1, OutputTech = 10, Connector = 0 },
            new DisplayInfo { DeviceName = @"\\.\DISPLAY3", Name = "DELL U2723QE", Width = 3840, Height = 2160, CurrentHz = 60,
                              EdidValid = true, EdidManufacturer = 0xAC10, EdidProduct = 0xA0B1, OutputTech = 10, Connector = 1 },
            new DisplayInfo { DeviceName = @"\\.\DISPLAY4", Name = "LG ULTRAGEAR", Width = 2560, Height = 1440, CurrentHz = 144,
                              EdidValid = false, MonitorPath = LgPath, OutputTech = 5 },
        };

        static List<int> FakeRates(DisplayInfo d)
        {
            if (d.IsInternal) return d.Width == 2880 ? new List<int> { 60, 120 } : new List<int> { 48, 60, 120, 165 };
            if (d.Name.StartsWith("DELL")) return new List<int> { 30, 50, 59, 60 };
            return new List<int> { 60, 100, 120, 144 };
        }

        // The 165 Hz built-in panel supports Dynamic refresh rate; the other displays don't
        static bool FakeDrr(DisplayInfo d) => d.DrrOn || (d.IsInternal && d.Width == 2560);

        static void KeyAssignment()
        {
            var l = Laptop();
            NativeDisplay.AssignKeys(l);
            Check(l[0].Key == "internal", "built-in panel → " + l[0].Key);
            Check(l[1].Key == "edid:AC10-A0B1:t10c0" && l[2].Key == "edid:AC10-A0B1:t10c1",
                  $"identical monitors told apart → {l[1].Key}, {l[2].Key}");
            Check(l[1].Name == "DELL U2723QE (1)" && l[2].Name == "DELL U2723QE (2)", $"identical monitors get numbered names → {l[1].Name}, {l[2].Name}");
            Check(l[3].Key == "path:" + LgPath, "monitor without EDID IDs uses its device path");

            // Same model on HDMI and DisplayPort, both port 0: the numbers follow the cable type, not the
            // Windows device names (which can swap after a restart)
            foreach (bool swapped in new[] { false, true })
            {
                var pair = new List<DisplayInfo>
                {
                    new DisplayInfo { DeviceName = swapped ? @"\\.\DISPLAY3" : @"\\.\DISPLAY2", Name = "DELL U2723QE", EdidValid = true,
                                      EdidManufacturer = 0xAC10, EdidProduct = 0xA0B1, OutputTech = 5, Connector = 0 },
                    new DisplayInfo { DeviceName = swapped ? @"\\.\DISPLAY2" : @"\\.\DISPLAY3", Name = "DELL U2723QE", EdidValid = true,
                                      EdidManufacturer = 0xAC10, EdidProduct = 0xA0B1, OutputTech = 10, Connector = 0 },
                };
                NativeDisplay.AssignKeys(pair);
                Check(pair[0].Name == "DELL U2723QE (1)" && pair[1].Name == "DELL U2723QE (2)",
                      $"identical monitors on different cable types keep their numbers{(swapped ? " after a restart" : "")} → {pair[0].Name}, {pair[1].Name}");
            }

            var single = new List<DisplayInfo> { Laptop()[1] };
            NativeDisplay.AssignKeys(single);
            Check(single[0].Key == "edid:AC10-A0B1", "single monitor keyed by model, so it keeps settings on any port");

            var noCcd = new List<DisplayInfo> { new DisplayInfo { DeviceName = @"\\.\DISPLAY7" } };
            NativeDisplay.AssignKeys(noCcd);
            Check(noCcd[0].Key == "gdi:DISPLAY7" && noCcd[0].Name == "Display 7", "fallback when Windows gives no monitor info");

            var clash = new List<DisplayInfo> { new DisplayInfo { DeviceName = @"\\.\DISPLAY1", MonitorPath = "x" },
                                                new DisplayInfo { DeviceName = @"\\.\DISPLAY2", MonitorPath = "x" } };
            NativeDisplay.AssignKeys(clash);
            Check(clash[0].Key != clash[1].Key, "duplicate IDs are made unique");
        }

        static void NearestRate()
        {
            var r = new List<int> { 48, 60, 120, 165 };
            Check(NativeDisplay.Nearest(r, 60) == 60, "exact match");
            Check(NativeDisplay.Nearest(r, 144) == 165, "144 → 165 on a panel without 144");
            Check(NativeDisplay.Nearest(r, 90) == 120, "tie 60/120 prefers higher");
            Check(NativeDisplay.Nearest(new List<int>(), 75) == 75, "no rate list → keeps wanted value");
        }

        static void SettingsTests()
        {
            string original = Settings.KeyPath;
            Settings.KeyPath = @"Software\PowerHz-SelfTest";
            try
            {
                void Wipe() => Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);
                var laptop = Laptop(); NativeDisplay.AssignKeys(laptop);

                // Fresh install
                Wipe();
                var s = Settings.Load();
                Check(s.FirstRun, "fresh install is detected as first run");
                Check(s.EnsureDisplays(laptop, FakeRates), "new displays are added");
                var i = s.Get("internal");
                Check(i != null && i.Managed && i.PluggedInHz == 165 && i.BatteryHz == 60, "built-in panel: switched, 165 Hz plugged in / 60 Hz battery");
                Check(laptop.Skip(1).All(d => s.Get(d.Key) != null && !s.Get(d.Key).Managed), "external monitors are left alone by default");
                Check(s.Get(laptop[1].Key).BatteryHz == 60 && s.Get(laptop[3].Key).PluggedInHz == 144, "external monitors get suggested rates ready");
                Check(!s.EnsureDisplays(laptop, FakeRates), "nothing re-added on second check");
                s.Save();

                var r = Settings.Load();
                Check(!r.FirstRun && r.Displays.Count == 4, "settings saved and reloaded (4 displays)");
                Check(r.Get(laptop[3].Key) != null, "ID containing backslashes survives the registry round trip");
                Check(r.Get("internal").PluggedInHz == 165, "values reloaded intact");

                // Upgrade from 1.1.x
                Wipe();
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.KeyPath))
                {
                    k.SetValue("Enabled", 1); k.SetValue("PluggedInHz", 120); k.SetValue("BatteryHz", 48);
                    k.SetValue("Display", "auto"); k.SetValue("Notifications", 0);
                }
                s = Settings.Load();
                s.EnsureDisplays(laptop, FakeRates);
                i = s.Get("internal");
                Check(!s.FirstRun && !s.Notifications, "1.1.x general settings kept");
                Check(i.Managed && i.PluggedInHz == 120 && i.BatteryHz == 48, "1.1.x rates moved to the display it controlled (120/48)");
                Check(laptop.Skip(1).All(d => !s.Get(d.Key).Managed), "1.1.x upgrade leaves other displays alone");
                s.Save();
                s = Settings.Load();
                Check(s.Get("internal").PluggedInHz == 120, "migrated settings persist");

                // 1.1.x user who had picked a specific display
                Wipe();
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.KeyPath))
                {
                    k.SetValue("PluggedInHz", 144); k.SetValue("BatteryHz", 60); k.SetValue("Display", @"\\.\DISPLAY4");
                }
                s = Settings.Load();
                s.EnsureDisplays(laptop, FakeRates);
                Check(s.Get(laptop[3].Key).Managed && !s.Get("internal").Managed, "1.1.x specific-display choice migrated to that display");

                // Desktop PC (no built-in panel): primary monitor is switched, others left alone
                Wipe();
                var desk = Laptop().Skip(1).ToList();
                desk[1].IsPrimary = true;
                NativeDisplay.AssignKeys(desk);
                s = Settings.Load();
                s.EnsureDisplays(desk, FakeRates);
                Check(s.Get(desk[1].Key).Managed && !s.Get(desk[0].Key).Managed && !s.Get(desk[2].Key).Managed,
                      "desktop: only the primary monitor is switched by default");
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false); } catch { }
                Settings.KeyPath = original;
            }
        }

        // ------------------------------------------------------------------ identity, late rates, events

        static DisplayInfo Dell(uint connector, bool primary = false) => new DisplayInfo
        {
            DeviceName = @"\\.\DISPLAY" + (connector + 1), Name = "DELL U2723QE", IsPrimary = primary,
            Width = 3840, Height = 2160, CurrentHz = 60,
            EdidValid = true, EdidManufacturer = 0xAC10, EdidProduct = 0xA0B1, OutputTech = 10, Connector = connector,
        };

        // What the app does with each display-change event: initial IDs, match to saved settings, add new ones
        static List<DisplayInfo> Connect(Settings s, params DisplayInfo[] displays)
        {
            var l = displays.ToList();
            NativeDisplay.AssignKeys(l);
            s.BindKeys(l);
            s.EnsureDisplays(l, FakeRates);
            return l;
        }

        static void IdentityTests()
        {
            Check(Settings.ModelFromKey("edid:AC10-A0B1:t10c1#DISPLAY3") == "edid:AC10-A0B1" &&
                  Settings.PortFromKey("edid:AC10-A0B1:t10c1#DISPLAY3") == "t10c1" &&
                  Settings.PortFromKey("edid:AC10-A0B1") == "" && Settings.ModelFromKey("path:" + LgPath) == null,
                  "model and port read back from saved IDs");

            string original = Settings.KeyPath;
            Settings.KeyPath = @"Software\PowerHz-SelfTest";
            try
            {
                void Wipe() => Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);

                // Desktop: monitor A alone → identical B added → B alone → both after a restart → A on a dock
                Wipe();
                var s = Settings.Load();
                var a = Connect(s, Dell(0, primary: true));
                string keyA = a[0].Key;
                var rA = s.Get(keyA);
                Check(rA != null && rA.Managed, $"A alone: switched by default ({keyA})");
                rA.PluggedInHz = 50; rA.BatteryHz = 30;   // the user's own choice

                var both = Connect(s, Dell(0, primary: true), Dell(1));
                string keyB = both[1].Key;
                Check(both[0].Key == keyA, $"A+B: A keeps its ID → {both[0].Key}");
                Check(s.Get(keyA).Managed && s.Get(keyA).PluggedInHz == 50 && s.Get(keyA).BatteryHz == 30,
                      "A+B: A is still switched at 50/30 Hz");
                Check(keyB != keyA && s.Get(keyB) != null && !s.Get(keyB).Managed, $"A+B: B gets its own settings, not switched ({keyB})");

                var bAlone = Connect(s, Dell(1, primary: true));
                Check(bAlone[0].Key == keyB && !s.Get(keyB).Managed, "B alone: B keeps its own settings, doesn't take over A's");
                Check(s.Get(keyA).PluggedInHz == 50 && s.Get(keyA).Managed, "B alone: A's settings untouched");
                s.Save();

                var r = Settings.Load();   // restart
                both = Connect(r, Dell(0, primary: true), Dell(1));
                Check(both[0].Key == keyA && both[1].Key == keyB, "both after restart: same IDs");
                Check(r.Get(keyA).Managed && r.Get(keyA).PluggedInHz == 50 && r.Get(keyA).BatteryHz == 30 && !r.Get(keyB).Managed,
                      "both after restart: A switched at 50/30 Hz, B not switched");
                Check(r.Displays.Count == 2, $"no duplicate settings created ({r.Displays.Count})");

                var docked = Connect(r, Dell(5, primary: true));
                Check(docked[0].Key == keyA, "a lone monitor on a new port or dock keeps the first monitor's settings");
                both = Connect(r, Dell(0, primary: true), Dell(1));
                Check(both[0].Key == keyA && both[1].Key == keyB && r.Displays.Count == 2, "back at the desk: A and B as before");

                // Upgrade from 1.2.0/1.2.1: lone-monitor settings without a port, identical-monitor ID with one
                Wipe();
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.KeyPath + @"\Displays\edid:AC10-A0B1"))
                { k.SetValue("Key", "edid:AC10-A0B1"); k.SetValue("Managed", 1); k.SetValue("PluggedInHz", 50); k.SetValue("BatteryHz", 30); }
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.KeyPath + @"\Displays\edid:AC10-A0B1:t10c1"))
                { k.SetValue("Key", "edid:AC10-A0B1:t10c1"); k.SetValue("Managed", 0); k.SetValue("PluggedInHz", 60); k.SetValue("BatteryHz", 60); }
                s = Settings.Load();
                Check(s.Get("edid:AC10-A0B1:t10c1").Port == "t10c1" && s.Get("edid:AC10-A0B1").Port == "", "1.2.x settings: port taken from the ID where there is one");
                both = Connect(s, Dell(0, primary: true), Dell(1));
                Check(both[0].Key == "edid:AC10-A0B1" && both[1].Key == "edid:AC10-A0B1:t10c1" && s.Displays.Count == 2,
                      $"1.2.x settings: both monitors find theirs → {both[0].Key}, {both[1].Key}");
                Check(s.Get("edid:AC10-A0B1").Port == "t10c0", "1.2.x settings: port remembered from now on");

                // Driver reports no rates at first (e.g. waking up or docking), then reports them
                Wipe();
                var lap = new List<DisplayInfo> { Laptop()[0] };
                NativeDisplay.AssignKeys(lap);
                s = Settings.Load();
                s.EnsureDisplays(lap, d => new List<int>());
                Check(s.Get("internal").Managed && s.Get("internal").PluggedInHz == 0 && s.Get("internal").BatteryHz == 0,
                      "no rates reported yet: display added, rates left unset");
                s.Save();
                s = Settings.Load();
                Check(!s.EnsureDisplays(lap, d => new List<int>()), "still no rates: nothing changes");
                Check(s.EnsureDisplays(lap, FakeRates) && s.Get("internal").PluggedInHz == 165 && s.Get("internal").BatteryHz == 60,
                      "rates reported later (after save and reload): filled in as 165/60 Hz");
                s.Get("internal").BatteryHz = 48; s.Get("internal").PluggedInHz = 0;
                s.EnsureDisplays(lap, FakeRates);
                Check(s.Get("internal").PluggedInHz == 165 && s.Get("internal").BatteryHz == 48, "only unset rates are filled; a chosen rate is kept");
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false); } catch { }
                Settings.KeyPath = original;
            }
        }

        static void LegacyKeyTests()
        {
            string original = Settings.KeyPath;
            Settings.KeyPath = @"Software\PowerHz-SelfTest";
            try
            {
                void Wipe()
                {
                    Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);
                    Registry.CurrentUser.DeleteSubKeyTree(Settings.LegacyKeyPath, false);
                }
                // Settings saved by Refresh Rate Switcher 1.2.x
                Wipe();
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.LegacyKeyPath))
                {
                    k.SetValue("Enabled", 1); k.SetValue("Notifications", 0);
                    // A value .NET can't read back must not stop the move (hand-edited or left by another tool)
                    try { k.SetValue("Junk", new byte[0], RegistryValueKind.None); } catch { }
                    using (var d = k.CreateSubKey(@"Displays\internal"))
                    { d.SetValue("Key", "internal"); d.SetValue("Name", "Built-in display"); d.SetValue("Managed", 1); d.SetValue("PluggedInHz", 120); d.SetValue("BatteryHz", 48); }
                    using (var d = k.CreateSubKey(@"Displays\path://?/DISPLAY#GSM5B7F"))
                    { d.SetValue("Key", @"path:\\?\DISPLAY#GSM5B7F"); d.SetValue("Managed", 0); d.SetValue("PluggedInHz", 144); d.SetValue("BatteryHz", 60); }
                }
                var s = Settings.Load();
                Check(!s.FirstRun && !s.Notifications, "general settings moved from Refresh Rate Switcher (not a first run)");
                var i = s.Get("internal");
                Check(i != null && i.Managed && i.PluggedInHz == 120 && i.BatteryHz == 48 && s.Displays.Count == 2,
                      "display settings moved from Refresh Rate Switcher (120/48 Hz, 2 displays)");
                Check(s.Get(@"path:\\?\DISPLAY#GSM5B7F") != null, "…including an ID with special characters");
                Check(Registry.CurrentUser.OpenSubKey(Settings.LegacyKeyPath) == null, "old settings removed once moved");
                Check(!Settings.MigrateLegacyKey(), "moved only once");

                // Settings already exist under the new name: an old leftover is ignored
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.LegacyKeyPath)) k.SetValue("Notifications", 1);
                Check(!Settings.MigrateLegacyKey() && !Settings.Load().Notifications, "existing PowerHz settings are never overwritten by old ones");

                // 1.1.x settings (no Displays key) still reach the display they controlled after the move
                Wipe();
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.LegacyKeyPath))
                { k.SetValue("PluggedInHz", 120); k.SetValue("BatteryHz", 48); k.SetValue("Display", "auto"); }
                var laptop = Laptop(); NativeDisplay.AssignKeys(laptop);
                s = Settings.Load();
                s.EnsureDisplays(laptop, FakeRates);
                Check(s.Get("internal").Managed && s.Get("internal").PluggedInHz == 120 && s.Get("internal").BatteryHz == 48,
                      "1.1.x settings moved and carried over to the display they controlled");
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(Settings.LegacyKeyPath, false); } catch { }
                Settings.KeyPath = original;
            }
        }

        static void DrrTests()
        {
            var rates = new List<int> { 48, 60, 120, 165 };
            var ds = new DisplaySettings { Managed = true, PluggedInHz = 165, BatteryHz = 165, BatteryDynamic = true };
            var ac = RateTarget.For(ds, true, rates, true);
            var bat = RateTarget.For(ds, false, rates, true);
            Check(!ac.Dynamic && ac.Hz == 165 && bat.Dynamic && bat.Hz == 165, "plugged in: fixed 165 Hz; on battery: Dynamic (165 Hz)");
            Check(bat.Text == "Dynamic (165 Hz)" && ac.Text == "165 Hz" && bat.Code != ac.Code, "Dynamic and the fixed rate are told apart");
            var noDrr = RateTarget.For(ds, false, rates, false);
            Check(!noDrr.Dynamic && noDrr.Hz == 165, "where Dynamic isn't available, the saved rate is used instead");
            Check(RateTarget.For(new DisplaySettings(), false, rates, true).Hz == 0, "nothing chosen yet: nothing to set");

            var panel = new DisplayInfo { CurrentHz = 165 };
            Check(ac.IsMet(panel) && !bat.IsMet(panel), "fixed 165 Hz is already set; Dynamic isn't");
            panel.DrrOn = true; panel.CurrentHz = 60;   // Windows may report the lower desktop rate while Dynamic is on
            Check(bat.IsMet(panel) && !ac.IsMet(panel), "with Dynamic on: Dynamic is met, and a fixed rate needs Dynamic turned off");
            Check(string.Join(",", NativeDisplay.VirtualDivisors(120, 60)) == "2,3" &&
                  NativeDisplay.VirtualDivisors(240, 60)[0] == 4 && NativeDisplay.VirtualDivisors(165, 60)[0] == 3 &&
                  NativeDisplay.VirtualDivisors(0, 60)[0] == 2,
                  "Dynamic's desktop rate: 120 Hz → 60 (÷2), 240 → 60 (÷4), 165 → 55 (÷3), as Windows sets it");
            Check(RateTarget.BaseHz(rates) == 60 && RateTarget.BaseHz(new List<int> { 100, 144 }) == 100, "Dynamic's low rate: 60 Hz, or the lowest");

            // New displays: Dynamic on battery where it's supported
            var laptop = Laptop(); NativeDisplay.AssignKeys(laptop);
            var s = new Settings();
            s.EnsureDisplays(laptop, FakeRates, FakeDrr);
            var i = s.Get("internal");
            Check(i.Managed && i.PluggedInHz == 165 && !i.PluggedInDynamic && i.BatteryDynamic && i.BatteryHz == 60,
                  "new panel with Dynamic refresh rate: 165 Hz plugged in, Dynamic on battery (60 Hz if Windows won't turn it on)");
            var dyn = RateTarget.For(i, false, FakeRates(laptop[0]), true);
            Check(dyn.Dynamic && dyn.Hz == 165, "…Dynamic goes up to the panel's 165 Hz");
            Check(laptop.Skip(1).All(d => !s.Get(d.Key).BatteryDynamic && !s.Get(d.Key).PluggedInDynamic), "displays without it keep fixed rates");
            var plain = new List<DisplayInfo> { new DisplayInfo { DeviceName = @"\\.\DISPLAY1", IsInternal = true, Width = 2880, Height = 1800, CurrentHz = 120 } };
            NativeDisplay.AssignKeys(plain);
            var s2 = new Settings(); s2.EnsureDisplays(plain, FakeRates, FakeDrr);
            Check(s2.Get("internal").BatteryHz == 60 && !s2.Get("internal").BatteryDynamic, "panel without Dynamic: 60 Hz on battery as before");
            var late = new Settings(); late.EnsureDisplays(laptop, d => new List<int>(), FakeDrr);
            late.EnsureDisplays(laptop, FakeRates, FakeDrr);
            Check(late.Get("internal").BatteryDynamic && late.Get("internal").BatteryHz == 60, "rates reported late: Dynamic on battery filled in too");

            // Choosing Dynamic in the app keeps the fixed rate chosen before as the fallback
            var host2 = new FakeHost(new List<DisplayInfo> { Laptop()[0] }, ac: false);
            host2.SetRate("internal", false, 48);
            host2.SetRate("internal", false, 165, dynamic: true);
            Check(host2.Settings.Get("internal").BatteryDynamic && host2.Settings.Get("internal").BatteryHz == 48,
                  "choosing Dynamic keeps 48 Hz as the fallback");

            // Saved and reloaded
            string original = Settings.KeyPath;
            Settings.KeyPath = @"Software\PowerHz-SelfTest";
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);
                s.Get("internal").PluggedInDynamic = true;
                s.Save();
                var r = Settings.Load().Get("internal");
                Check(r.BatteryDynamic && r.PluggedInDynamic && r.BatteryHz == 60 && !r.DrrRefused, "Dynamic choices saved and reloaded");
                s.Get("internal").BatteryDynamicHz = 120; s.Get("internal").DrrKnown = true;
                s.Get("internal").DrrRefusedTops = new List<int> { 144, 165 };
                s.Save();
                r = Settings.Load().Get("internal");
                Check(r.BatteryDynamicHz == 120 && r.DrrKnown && string.Join(",", r.DrrRefusedTops) == "144,165",
                      "chosen Dynamic top rate, known support and refused top rates saved and reloaded");
                s.Get("internal").DrrRefused = true; s.Save();
                Check(Settings.Load().Get("internal").DrrRefused, "a display where Windows ignored Dynamic is remembered");
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false); } catch { }
                Settings.KeyPath = original;
            }

            // Several Dynamic options (e.g. a monitor with Dynamic 120 Hz and Dynamic 240 Hz)
            var mon = new List<int> { 60, 120, 144, 240 };
            Check(string.Join(",", RateTarget.DynamicTops(mon)) == "240,144,120" && RateTarget.DynamicTops(new List<int> { 48, 60 }).Count == 0, "Dynamic top rates: every rate of 120 Hz or more, highest first");
            var m = new DisplaySettings { Managed = true, PluggedInHz = 240, BatteryHz = 60 };
            TrayApp.Store(m, false, 120, true);
            var t120 = RateTarget.For(m, false, mon, true);
            Check(t120.Dynamic && t120.Hz == 120 && m.BatteryHz == 60 && m.BatteryDynamicHz == 120, "choosing Dynamic (120 Hz) keeps 60 Hz as the fallback");
            TrayApp.Store(m, false, 240, true);
            Check(RateTarget.For(m, false, mon, true).Hz == 240, "…then Dynamic (240 Hz)");
            var on120 = new DisplayInfo { DrrOn = true, PhysicalHz = 120, CurrentHz = 60 };
            Check(t120.IsMet(on120) && !RateTarget.For(m, false, mon, true).IsMet(on120),
                  "Dynamic up to 120 Hz on: met for Dynamic (120 Hz), not for Dynamic (240 Hz)");
            Check(RateTarget.For(new DisplaySettings { BatteryHz = 60, BatteryDynamic = true }, false, mon, true).Hz == 240,
                  "Dynamic with no top chosen (older settings): the highest");
            Check(RateTarget.For(m, false, new List<int> { 60, 120 }, true).Hz == 120, "chosen top no longer offered: the nearest one");

            // When to offer Dynamic (the 60 Hz case: Windows can't be asked below 120 Hz)
            var panel60 = new DisplayInfo { IsInternal = true, CurrentHz = 60, PhysicalHz = 60 };
            var ext = new DisplayInfo { IsInternal = false, CurrentHz = 60, PhysicalHz = 60 };
            var r120 = new List<int> { 48, 60, 120 };
            bool asked = false;
            Func<bool?> unknown = () => { asked = true; return null; };
            Check(TrayApp.DecideDrr(panel60, new DisplaySettings(), r120, true, false, false, unknown, out _) && asked,
                  "built-in screen at 60 Hz, never seen: Dynamic offered (can't be asked at 60 Hz)");
            Check(!TrayApp.DecideDrr(ext, new DisplaySettings(), r120, true, false, false, unknown, out _), "external monitor at 60 Hz, never seen: not offered");
            var known = new DisplaySettings { DrrKnown = true };
            asked = false;
            Check(TrayApp.DecideDrr(ext, known, r120, true, false, false, unknown, out _) && !asked, "known to work: offered without asking Windows");
            var yes = new DisplaySettings();
            Check(TrayApp.DecideDrr(ext, yes, r120, true, false, false, () => true, out bool ch) && yes.DrrKnown && ch, "Windows says yes: remembered");
            Check(!TrayApp.DecideDrr(panel60, new DisplaySettings(), r120, true, false, false, () => false, out _), "Windows says no at 120 Hz+: not offered");
            Check(!TrayApp.DecideDrr(panel60, new DisplaySettings { DrrRefused = true, DrrKnown = false }, r120, true, false, false, () => true, out _),
                  "Windows ignored it here before: not offered");
            var refused = new DisplaySettings { DrrRefused = true };
            Check(TrayApp.DecideDrr(new DisplayInfo { DrrOn = true }, refused, r120, true, false, false, () => false, out bool ch2) && !refused.DrrRefused && refused.DrrKnown && ch2,
                  "seen on (e.g. turned on in Windows Settings): offered again and remembered");
            Check(!TrayApp.DecideDrr(panel60, known, new List<int> { 48, 60 }, true, false, false, unknown, out _), "no rate of 120 Hz or more: not offered");
            Check(!TrayApp.DecideDrr(panel60, known, r120, false, false, false, unknown, out _), "Windows 10: not offered");

            Check(!TrayApp.DecideDrr(panel60, new DisplaySettings(), r120, true, false, true, unknown, out _),
                  "…but not as a new display's default until Windows confirms it (a laptop without Dynamic mustn't try it on every start)");
            Check(TrayApp.DecideDrr(panel60, new DisplaySettings(), r120, true, false, true, () => true, out _), "confirmed by Windows: default too");
            Check(!TrayApp.DecideDrr(panel60, known, r120, true, true, false, unknown, out _), "turning it on failed this session: not tried again (even if known to work)");

            DrrScenarios();

            // Tray tooltip: Windows Forms allows 63 characters; the longest cases fit without cutting
            var dynOn = new DisplayInfo { DrrOn = true, PhysicalHz = 240, CurrentHz = 60 };
            var tips = new[]
            {
                TrayApp.Tooltip(true, false, dynOn, 1, 1, new RateTarget(240, true), new RateTarget(240, true)),
                TrayApp.Tooltip(true, true, dynOn, 1, 1, new RateTarget(165, false), new RateTarget(120, true)),
                TrayApp.Tooltip(true, false, dynOn, 12, 12, null, null),
                TrayApp.Tooltip(false, false, dynOn, 1, 1, null, null),
            };
            foreach (var tip in tips) Info("tooltip: " + tip.Replace("\n", " | "));
            Check(tips.All(x => x.Length <= 63) && tips[0] == "Dynamic 240 Hz · On battery\nAC Dyn 240 · Battery Dyn 240",
                  $"tooltips fit in 63 characters (longest {tips.Max(x => x.Length)})");

            // Re-apply bookkeeping: switching between Dynamic and fixed at the same top rate is a change
            var c = new ApplyCache();
            c.Succeeded("internal", @"\\.\DISPLAY1", bat.Code, false);
            Check(c.Skip("internal", @"\\.\DISPLAY1", bat.Code, false) && !c.Skip("internal", @"\\.\DISPLAY1", new RateTarget(165, false).Code, false),
                  "Dynamic set once isn't set again; picking fixed 165 Hz instead is");

            // Tray menu
            using (var menu = new ContextMenuStrip())
            {
                var host = new FakeHost(new List<DisplayInfo> { Laptop()[0] }, ac: false);
                host.SetRate("internal", false, 165, dynamic: true);
                TrayMenu.Build(menu, host);
                var t = MenuTexts(menu.Items);
                foreach (var line in t) Info(line);
                Check(t.Any(x => x.StartsWith("On battery: Dynamic (165 Hz)")) && t.Any(x => x.Trim() == "[x] Dynamic (165 Hz)") &&
                      t.Any(x => x.Trim() == "Dynamic (120 Hz)"),
                      "menu: Dynamic (165 Hz) ticked for the battery, Dynamic (120 Hz) offered too");
                Check(t.Any(x => x.StartsWith("Plugged in: 165 Hz")), "menu: plugged in still a fixed rate");
                var noDyn = new FakeHost(new List<DisplayInfo> { Laptop()[1] }, ac: false);
                TrayMenu.Build(menu, noDyn);
                Check(!MenuTexts(menu.Items).Any(x => x.Contains("Dynamic")), "menu: no Dynamic for a display without it");
            }
            Check(SettingsForm.DiagnosticText(new FakeHost(Laptop(), true)).Contains("dynamic refresh rate: off, supported"),
                  "system info reports Dynamic refresh rate support");
        }

        /// <summary>Plays Windows for TrayApp.ApplyDisplay: records calls and changes the display like Windows would.</summary>
        sealed class FakeDriver : TrayApp.IDisplayDriver
        {
            public readonly List<string> Calls = new List<string>();
            public DisplayInfo D;
            public Func<int, DrrFailure> Dynamic = top => DrrFailure.None;   // what Windows does when asked for Dynamic
            public bool FixedFails, LastCheck;
            public string SetFixedRate(string dev, int hz, bool drrOn)
            {
                Calls.Add($"fixed {hz}");
                LastCheck = drrOn;
                if (FixedFails) return "driver busy";
                D.DrrOn = false; D.CurrentHz = hz; D.PhysicalHz = hz;
                return null;
            }
            public string EnableDrr(string dev, int top, int baseHz, out DrrFailure failure)
            {
                Calls.Add($"dynamic {top}");
                failure = Dynamic(top);
                D.CurrentHz = top; D.PhysicalHz = top;   // the panel is set to the top rate first
                if (failure == DrrFailure.None) { D.DrrOn = true; D.CurrentHz = baseHz; return null; }
                return "refused";
            }
        }

        static void DrrScenarios()
        {
            var mon = new List<int> { 60, 120, 144, 240 };
            DisplayInfo Screen(bool internalPanel) => new DisplayInfo { Key = internalPanel ? "internal" : "edid:30AE-1234", DeviceName = @"\\.\DISPLAY1",
                                                                       Name = "Test", IsInternal = internalPanel, Width = 3840, Height = 2160, CurrentHz = 60, PhysicalHz = 60 };
            // One full pass (power change), or a display change, like TrayApp.Apply does for one display
            string Pass(DisplayInfo d, DisplaySettings ds, bool ac, bool displayChange, ApplyCache cache, HashSet<string> blocked, FakeDriver drv, Func<bool?> ask)
            {
                drv.Calls.Clear();
                if (!displayChange) cache.Clear();
                bool drr = TrayApp.DecideDrr(d, ds, mon, true, blocked.Contains(TrayApp.DrrKey(d)), false, ask, out _);
                var o = TrayApp.ApplyDisplay(d, ds, ac, mon, ds.Dynamic(ac) && drr, displayChange, cache, blocked, drv);
                return string.Join(", ", drv.Calls) + (o.NoticeTitle != null ? " | " + o.NoticeTitle : "");
            }

            // 1. The flicker loop: Dynamic known to work, but this top rate fails (not final); setting the fixed
            //    fallback causes a display change, which must not try Dynamic again, nor the next power change
            {
                var d = Screen(false);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60, DrrKnown = true };
                TrayApp.Store(ds, false, 144, true);
                var drv = new FakeDriver { D = d, Dynamic = top => DrrFailure.Error };
                var cache = new ApplyCache(); var blocked = new HashSet<string>();
                string first = Pass(d, ds, false, false, cache, blocked, drv, () => null);
                Info("flicker scenario, unplug: " + first);
                Check(first.StartsWith("dynamic 144, fixed 60"), "Dynamic fails: the fixed fallback straight away");
                string after = Pass(d, ds, false, true, cache, blocked, drv, () => null);
                Check(after == "", $"…the display change that causes doesn't try Dynamic again (no loop) [{after}]");
                Check(Pass(d, ds, false, false, cache, blocked, drv, () => null) == "", "…nor the next power change in this session");
                blocked.Clear();   // waking up or opening the settings window
                Check(Pass(d, ds, false, false, cache, blocked, drv, () => null).StartsWith("dynamic 144"), "after waking: tried once more");
            }

            // 2. A 144 Hz laptop without Dynamic, started on battery at 60 Hz (Windows can't be asked at 60 Hz)
            {
                var d = Screen(true);
                var s = new Settings();
                s.EnsureDisplays(new List<DisplayInfo> { d }, x => mon,
                                 x => TrayApp.DecideDrr(x, s.Get(x.Key), mon, true, false, true, () => null, out _));
                var ds = s.Get("internal");
                Check(!ds.BatteryDynamic && ds.BatteryHz == 60, "new laptop, support unknown: fixed 60 Hz on battery by default, not Dynamic");
                Check(TrayApp.DecideDrr(d, ds, mon, true, false, false, () => null, out _), "…Dynamic still offered, so it can be chosen");
                TrayApp.Store(ds, false, 240, true);   // the user chooses it
                var drv = new FakeDriver { D = d, Dynamic = top => DrrFailure.Refused };
                var cache = new ApplyCache(); var blocked = new HashSet<string>();
                string r = Pass(d, ds, false, false, cache, blocked, drv, () => null);
                Check(r.StartsWith("dynamic 240, fixed 60") && r.Contains("isn't available") && ds.DrrRefused,
                      $"Windows refuses at the top rate: fixed 60 Hz, and Dynamic isn't offered again [{r}]");
                d.CurrentHz = 60; d.PhysicalHz = 60;
                Check(Pass(d, ds, false, false, new ApplyCache(), new HashSet<string>(), drv, () => null) == "",
                      "…next start: no attempt, no flicker, no message");
            }

            // 3. A monitor with Dynamic at 120 and 240 Hz but not 144 Hz
            {
                var d = Screen(false);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60, DrrKnown = true };
                TrayApp.Store(ds, false, 144, true);
                var drv = new FakeDriver { D = d, Dynamic = top => top == 144 ? DrrFailure.Refused : DrrFailure.None };
                var blocked3 = new HashSet<string>();   // the same session throughout
                var o144 = TrayApp.ApplyDisplay(d, ds, false, mon, true, false, new ApplyCache(), blocked3, drv);
                string r = string.Join(", ", drv.Calls);
                Check(r.StartsWith("dynamic 144, fixed 60") && ds.DrrRefusedTops.Contains(144) && !ds.DrrRefused,
                      $"Dynamic (144 Hz) refused: only that option is dropped [{r}]");
                Check(o144.Set == null && o144.NoticeText.Contains("Using 60 Hz instead"),
                      "…one message saying the fallback rate (no second 'Refresh rate set to' over it)");
                Check(blocked3.Count == 0 && TrayApp.DecideDrr(d, ds, mon, true, blocked3.Contains(TrayApp.DrrKey(d)), false, () => null, out _),
                      "…and the other Dynamic options stay offered in the same session (a final no doesn't block the display)");
                Check(string.Join(",", RateTarget.DynamicTops(mon, ds)) == "240,120", "…Dynamic (240 Hz) and (120 Hz) still offered");
                var t = RateTarget.For(ds, false, mon, true);
                Check(!t.Dynamic && t.Hz == 60, "…the refused choice gives the fixed 60 Hz, not another Dynamic option");
                TrayApp.Store(ds, false, 240, true);
                d.CurrentHz = 60; d.PhysicalHz = 60;
                r = Pass(d, ds, false, false, new ApplyCache(), blocked3, drv, () => null);
                Check(r == "dynamic 240" && d.DrrOn, $"choosing Dynamic (240 Hz) then works [{r}]");
                Check(Pass(d, ds, false, true, new ApplyCache(), new HashSet<string>(), drv, () => null) == "", "…and is left alone once on");
            }

            // 4. Turning it on remembers that it works (also with several displays: no window or menu needed)
            {
                var d = Screen(true);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60 };
                TrayApp.Store(ds, false, 120, true);
                var o = TrayApp.ApplyDisplay(d, ds, false, mon, true, false, new ApplyCache(), new HashSet<string>(), new FakeDriver { D = d });
                Check(o.Set == "Dynamic (120 Hz)" && ds.DrrKnown && o.SettingsChanged, "Dynamic turned on: remembered as working right away");
            }

            // 5. Windows accepts but ignores it on a display never seen working: not offered again
            {
                var d = Screen(true);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60 };
                TrayApp.Store(ds, false, 240, true);
                TrayApp.ApplyDisplay(d, ds, false, mon, true, false, new ApplyCache(), new HashSet<string>(),
                                     new FakeDriver { D = d, Dynamic = top => DrrFailure.Ignored });
                Check(ds.DrrRefused && d.CurrentHz == 60, "ignored by Windows: fixed 60 Hz, Dynamic not offered again");
                d.DrrOn = true; d.PhysicalHz = 240;   // …until it's seen on (e.g. turned on in Windows Settings)
                Check(TrayApp.DecideDrr(d, ds, mon, true, false, false, () => null, out _) && !ds.DrrRefused && ds.DrrKnown, "seen on later: offered again");
            }

            // 7. Dynamic turned off leaving the desktop at 60 Hz and the panel at 120 Hz: 60 Hz isn't "already set"
            {
                var d = Screen(true);
                d.CurrentHz = 60; d.PhysicalHz = 120;
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60 };
                var drv = new FakeDriver { D = d };
                string r = Pass(d, ds, false, false, new ApplyCache(), new HashSet<string>(), drv, () => null);
                Check(r == "fixed 60" && drv.LastCheck, $"desktop 60 Hz but panel 120 Hz: set again, checking the panel [{r}]");
                Check(new RateTarget(60, false).IsMet(new DisplayInfo { CurrentHz = 60, PhysicalHz = 59.94 }) &&
                      new RateTarget(60, false).IsMet(new DisplayInfo { CurrentHz = 60 }), "…59.94 Hz panels and unreported panel rates still count as 60 Hz");
            }

            // 8. Neither Dynamic nor the fallback could be set: the message says so (not "Using 60 Hz instead")
            {
                var d = Screen(true);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60, DrrKnown = true };
                TrayApp.Store(ds, false, 240, true);
                var o = TrayApp.ApplyDisplay(d, ds, false, mon, true, false, new ApplyCache(), new HashSet<string>(),
                                             new FakeDriver { D = d, Dynamic = top => DrrFailure.Error, FixedFails = true });
                Check(o.NoticeText.Contains("couldn't be set either") && o.Retry, $"fallback failed too: said so, and retried [{o.NoticeText}]");
            }

            // 9. Woken to the lock screen: Windows denies every change. Not taken as "unsupported", Dynamic not blocked,
            //    no fallback, no notice; tried again (and after unlocking)
            {
                var d = Screen(true);
                d.CurrentHz = 120; d.PhysicalHz = 120;
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 120, BatteryHz = 60, DrrKnown = true };
                TrayApp.Store(ds, false, 120, true);
                var blocked = new HashSet<string>();
                var drv = new FakeDriver { D = d, Dynamic = top => DrrFailure.Busy };
                var o = TrayApp.ApplyDisplay(d, ds, false, mon, true, false, new ApplyCache(), blocked, drv);
                Check(o.Busy && o.Retry && o.NoticeTitle == null && blocked.Count == 0 && ds.DrrRefusedTops.Count == 0 && !ds.DrrRefused &&
                      !drv.Calls.Any(c => c.StartsWith("fixed")),
                      $"lock screen after waking: retried later, Dynamic still offered, no fallback or notice [{string.Join(", ", drv.Calls)}]");
                Check(RateTarget.DynamicTops(mon, ds).Contains(120), "…and Dynamic (120 Hz) is still offered");
            }

            // 10. Switching at once after unplugging, with the graphics driver still busy: a refusal then is tried
            //     again before Dynamic is remembered as not available, before falling back and before any message
            {
                var d = Screen(true);
                d.CurrentHz = 120; d.PhysicalHz = 120;
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 120, BatteryHz = 60, DrrKnown = true };
                TrayApp.Store(ds, false, 120, true);
                foreach (var why in new[] { DrrFailure.Refused, DrrFailure.Ignored, DrrFailure.Error })
                {
                    d.DrrOn = false;
                    var cache = new ApplyCache(); var blocked = new HashSet<string>();
                    var drv = new FakeDriver { D = d, Dynamic = top => why };
                    var o = TrayApp.ApplyDisplay(d, ds, false, mon, true, false, cache, blocked, drv, early: true);
                    Check(o.Retry && !o.Busy && o.NoticeTitle == null && !o.SettingsChanged && blocked.Count == 0 &&
                          ds.DrrRefusedTops.Count == 0 && !ds.DrrRefused && !drv.Calls.Any(c => c.StartsWith("fixed")),
                          $"{why} right after unplugging: nothing remembered, no fallback, tried again [{string.Join(", ", drv.Calls)}]");
                    drv.Dynamic = top => DrrFailure.None;
                    o = TrayApp.ApplyDisplay(d, ds, false, mon, true, true, cache, blocked, drv);
                    Check(o.Set == "Dynamic (120 Hz)" && !o.Retry, "…and the retry turns it on");
                }
                d.DrrOn = false;
                {
                    var cache = new ApplyCache(); var blocked = new HashSet<string>();
                    var drv = new FakeDriver { D = d, Dynamic = top => DrrFailure.Refused };
                    TrayApp.ApplyDisplay(d, ds, false, mon, true, false, cache, blocked, drv, early: true);
                    var o = TrayApp.ApplyDisplay(d, ds, false, mon, true, true, cache, blocked, drv);
                    Check(ds.DrrRefusedTops.Contains(120) && o.NoticeTitle != null && d.CurrentHz == 60, "refused again on the retry: that's Windows' answer, fixed 60 Hz");
                }
            }

            // 11. The same for a fixed rate: no warning unless the retry fails too, then exactly one
            {
                var d = Screen(true);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60 };
                var drv = new FakeDriver { D = d, FixedFails = true };
                var cache = new ApplyCache(); var blocked = new HashSet<string>();
                var o1 = TrayApp.ApplyDisplay(d, ds, true, mon, false, false, cache, blocked, drv, early: true);
                var o2 = TrayApp.ApplyDisplay(d, ds, true, mon, false, true, cache, blocked, drv);
                var o3 = TrayApp.ApplyDisplay(d, ds, true, mon, false, true, cache, blocked, drv);
                Check(o1.Retry && o1.NoticeTitle == null && o2.NoticeTitle != null && o3.NoticeTitle == null,
                      "driver refuses a fixed rate right after plugging in: quiet at first, one warning if it keeps refusing");
                var o4 = TrayApp.ApplyDisplay(d, ds, true, mon, false, true, new ApplyCache(), blocked, drv);
                Check(o4.NoticeTitle != null, "…a rate chosen in the app still warns straight away");
            }

            // 6. Fixed rates still switch and retry as before
            {
                var d = Screen(true);
                var ds = new DisplaySettings { Key = d.Key, Managed = true, PluggedInHz = 240, BatteryHz = 60 };
                var drv = new FakeDriver { D = d };
                Check(Pass(d, ds, true, false, new ApplyCache(), new HashSet<string>(), drv, () => null) == "fixed 240", "plugged in: fixed 240 Hz");
                Check(Pass(d, ds, true, false, new ApplyCache(), new HashSet<string>(), drv, () => null) == "", "already set: nothing to do");
            }
        }

        static void CacheTests()
        {
            int listed = 0, rateQueries = 0, clock = 1000;
            var reported = new List<int>();   // what the "driver" reports; empty at first
            var cache = new DisplayCache(() => { listed++; return Laptop(); },
                                         d => { rateQueries++; return new List<int>(reported); },
                                         () => clock);
            var a = cache.Displays(); cache.Displays(); cache.Displays();
            Check(listed == 1 && ReferenceEquals(a, cache.Displays()), "displays listed once for several uses in one event");
            clock += DisplayCache.MaxAgeMs;
            cache.Displays();
            Check(listed == 2, $"listed again after {DisplayCache.MaxAgeMs} ms, so it can't go stale");
            cache.Displays(); cache.Invalidate(); cache.Displays();
            Check(listed == 3, "listed again straight after a display change");
            cache.InvalidateDisplays(); cache.Displays();
            Check(listed == 4, "listed again after a rate change (icon shows the new rate)");
            clock -= 100000; cache.Displays();
            Check(listed == 5, "clock going backwards doesn't freeze the cache");

            var d0 = a[0];
            Check(cache.Rates(d0).Count == 0 && cache.Rates(d0).Count == 0 && rateQueries == 2, "no rates reported: asked again every time");
            reported.AddRange(new[] { 60, 120 });
            cache.Rates(d0); cache.Rates(d0); cache.Rates(d0);
            Check(rateQueries == 3 && cache.Rates(d0).Count == 2, "rates reported: asked once, then reused");
            cache.InvalidateDisplays(); cache.Rates(d0);
            Check(rateQueries == 3, "a rate change keeps the rate lists");
            var other = Laptop()[0]; other.Width = 1920; other.Height = 1080;
            cache.Rates(other);
            Check(rateQueries == 4, "a different resolution has its own rate list");
            cache.Invalidate(); cache.Rates(d0);
            Check(rateQueries == 5, "a display change drops the rate lists");
        }

        static void EventTests()
        {
            Check(TrayApp.ResolveReason("power status", ac: false, lastAC: true) == "power change", "unplugging counts as a power change");
            Check(TrayApp.ResolveReason("power status", ac: true, lastAC: true) == "display change",
                  "battery-% update on the same power source doesn't re-apply (keeps a rate picked in Windows)");
            Check(TrayApp.ResolveReason("resume", true, true) == "resume" && TrayApp.FullApply("resume") && !TrayApp.FullApply("retry"),
                  "wake from sleep still re-applies; retries don't reset anything");

            Check(TrayApp.Rank("power status") < TrayApp.Rank("resume") && TrayApp.Rank("display change") < TrayApp.Rank("power status") &&
                  TrayApp.Rank("retry") == TrayApp.Rank("display change") && TrayApp.Rank("") == 0,
                  "a battery-% update right after waking doesn't cancel the wake re-apply; power events outrank display changes");
            Check(TrayApp.KeepPending("power status", "power status") && !TrayApp.KeepPending("power status", "") &&
                  !TrayApp.KeepPending("power status", "display change") && !TrayApp.KeepPending("resume", "power status") &&
                  TrayApp.KeepPending("display change", "power status"),
                  "a burst of power notifications doesn't push the switch back; wake still takes over");
            Check(TrayApp.SwitchNow(true, "", long.MaxValue) && TrayApp.SwitchNow(true, "display change", 60000) && TrayApp.SwitchNow(true, "power status", 60000),
                  "plugging in or unplugging switches at once, whatever else was waiting");
            Check(!TrayApp.SwitchNow(false, "", long.MaxValue), "a battery-% update doesn't");
            Check(!TrayApp.SwitchNow(true, "", 300), "a charger that drops out while connecting: waits to see where it settles");
            Check(!TrayApp.SwitchNow(true, "resume", long.MaxValue), "just woken: left to the wake re-apply");
            Check(TrayApp.ReadAC(PowerLineStatus.Online, false) && !TrayApp.ReadAC(PowerLineStatus.Offline, true) &&
                  TrayApp.ReadAC(PowerLineStatus.Unknown, true) && !TrayApp.ReadAC(PowerLineStatus.Unknown, false),
                  "power source reported as unknown for a moment: the last known one counts");
            Check(TrayApp.RetryMs(0, false) == 1000 && TrayApp.RetryMs(2, false) == 5000 && TrayApp.RetryMs(3, false) == null &&
                  TrayApp.RetryMs(0, true) == 500 && TrayApp.RetryMs(7, true) == 5000 && TrayApp.RetryMs(8, true) == null,
                  "a refused change is tried again after 1 s, then less often, and not for ever");

            DisplayInfo At(int hz, int w = 1920, bool dyn = false) => new DisplayInfo { DeviceName = "X", Width = w, Height = 1080, CurrentHz = hz, DrrOn = dyn, PhysicalHz = dyn ? 120 : 0 };
            var shown = new TrayApp.Shown(At(60));
            Check(shown.RateReset(At(120)) && shown.RateReset(At(60, dyn: true)) && !shown.RateReset(At(60)) && !shown.RateReset(At(165, w: 1280)),
                  "a rate reset right after switching is noticed; a full-screen game's resolution isn't taken for one");

            Check(TrayApp.KeepPending("display change", "retry") && !TrayApp.KeepPending("power status", "retry") && !TrayApp.KeepPending("retry", ""),
                  "a display change (often the app's own first try) doesn't put off the retry; plugging in does replace it");

            Check(TrayApp.PowerWaitMs <= 500, $"looks again {TrayApp.PowerWaitMs} ms after any other power notification");

            Check(SettingsForm.WindowsName("Windows 10 Pro", "26100") == "Windows 11 Pro" &&
                  SettingsForm.WindowsName("Windows 10 Home", "19045") == "Windows 10 Home" &&
                  SettingsForm.WindowsName(null, null) == "Windows",
                  "system info names Windows 11 correctly");

            const string D1 = @"\\.\DISPLAY1", D2 = @"\\.\DISPLAY2", D3 = @"\\.\DISPLAY3";
            var c = new ApplyCache();
            Check(!c.Skip("d", D1, 120, true), "new display is set");
            c.Succeeded("d", D1, 120, true);
            Check(c.Skip("d", D1, 120, true) && !c.Skip("d", D1, 60, false), "a rate that was set isn't set again until the target changes");
            Check(!c.Skip("d", D3, 120, true), "a monitor that reconnected (new Windows device name) is set again");
            Check(c.Failed("e", D2, 120, true) == 1 && !c.Skip("e", D2, 120, true), "a refused change is tried again on the next display change");
            Check(c.Failed("e", D2, 120, true) == 2 && c.Failed("e", D2, 120, true) == ApplyCache.MaxTries && c.Skip("e", D2, 120, true),
                  $"…but gives up after {ApplyCache.MaxTries} tries");
            Check(c.Failed("e", D3, 120, true) == 1, "…and starts counting afresh after a reconnect");
            Check(c.Failed("e", D3, 60, false) == 1, "a new target counts afresh");
            c.Succeeded("e", D3, 60, false);
            Check(c.Skip("e", D3, 60, false), "success after failures is remembered");
            c.Forget("e");
            Check(!c.Skip("e", D3, 60, false) && c.Skip("d", D1, 120, true), "a change made in the app sets only that display again");
            c.Succeeded("e", D3, 60, false);
            c.KeepOnly(new[] { "e" });
            Check(!c.Skip("d", D1, 120, true), "unplugged display is set again when reconnected");
            c.Clear();
            Check(!c.Skip("e", D3, 60, false), "power change starts afresh");
        }

        static void RobustnessTests()
        {
            Check(!Settings.DisabledInWindows(null) && !Settings.DisabledInWindows(new byte[] { 2, 0, 0, 0 }) &&
                  !Settings.DisabledInWindows(new byte[] { 6, 0 }) && Settings.DisabledInWindows(new byte[] { 3, 0, 0, 0 }) &&
                  Settings.DisabledInWindows(new byte[] { 7 }),
                  "Windows' Startup apps switch read correctly (2/6 = on, 3/7 = off, none = on)");

            string original = Settings.KeyPath;
            Settings.KeyPath = @"Software\PowerHz-SelfTest";
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);
                using (var k = Registry.CurrentUser.CreateSubKey(Settings.KeyPath))
                {
                    k.SetValue("Enabled", "not a number", RegistryValueKind.String);
                    k.SetValue("Notifications", "0", RegistryValueKind.String);
                    using (var d = k.CreateSubKey(@"Displays\internal"))
                    {
                        d.SetValue("Key", "internal");
                        d.SetValue("Managed", 1, RegistryValueKind.DWord);
                        d.SetValue("PluggedInHz", new byte[] { 1, 2, 3 }, RegistryValueKind.Binary);
                        d.SetValue("BatteryHz", "60", RegistryValueKind.String);
                    }
                }
                var s = Settings.Load();
                var i = s.Get("internal");
                Check(s.Enabled && !s.Notifications && i != null && i.Managed && i.PluggedInHz == 0 && i.BatteryHz == 60,
                      "damaged or hand-edited settings load with defaults instead of stopping the app");
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(Settings.KeyPath, false);
                Settings.KeyPath = original;
            }
        }

        // ------------------------------------------------------------------ UI

        sealed class FakeHost : IAppHost
        {
            readonly List<DisplayInfo> _displays;
            public FakeHost(List<DisplayInfo> displays, bool ac)
            {
                _displays = displays;
                NativeDisplay.AssignKeys(_displays);
                OnAC = ac;
                Settings = new Settings();
                Settings.EnsureDisplays(_displays, FakeRates);
            }
            public Settings Settings { get; }
            public bool OnAC { get; set; }
            public List<DisplayInfo> Displays() => _displays;
            public List<int> Rates(DisplayInfo d) => FakeRates(d);
            public bool DrrSupported(DisplayInfo d) => FakeDrr(d);
            public void SetEnabled(bool on) => Settings.Enabled = on;
            public void SetManaged(string key, bool on) => Settings.Get(key).Managed = on;
            public void SetRate(string key, bool forAC, int hz, bool dynamic = false) => TrayApp.Store(Settings.Get(key), forAC, hz, dynamic);
            public void SetNotifications(bool on) => Settings.Notifications = on;
            public void SetTheme(AppTheme theme) => Settings.Theme = theme;
            public bool StartupEnabled { get; set; } = true;
            public void OpenSettings(bool about = false) { }
            public void Exit() { }
        }

        static List<string> MenuTexts(ToolStripItemCollection items, string indent = "")
        {
            var list = new List<string>();
            foreach (ToolStripItem it in items)
            {
                if (it is ToolStripSeparator) { list.Add(indent + "----"); continue; }
                var mi = it as ToolStripMenuItem;
                list.Add(indent + (mi != null && mi.Checked ? "[x] " : "") + it.Text + (it.Enabled ? "" : " (disabled)"));
                if (mi != null && mi.DropDownItems.Count > 0) list.AddRange(MenuTexts(mi.DropDownItems, indent + "    "));
            }
            return list;
        }

        static void MenuTests()
        {
            using (var menu = TrayMenu.Create(new FakeHost(Laptop(), ac: true)))
            {
                menu.Show(0, 0);
                Check(menu.Visible && menu.Items.Count > 5, "the very first click on the tray icon opens the menu");
                menu.Close();
            }
            Check(Balloon.StructSize == (IntPtr.Size == 8 ? 976 : 956), $"notification struct size {Balloon.StructSize}");
            using (var menu = new ContextMenuStrip())
            {
                var one = new FakeHost(new List<DisplayInfo> { Laptop()[0] }, ac: false);
                TrayMenu.Build(menu, one);
                var t = MenuTexts(menu.Items);
                foreach (var line in t) Info(line);
                Check(t.Contains("Settings…") && t.Contains("About") && t.Contains("Exit"), "single display: Settings, About and Exit present");
                Check(t.Any(x => x.StartsWith("Plugged in: 165 Hz")) && t.Any(x => x.StartsWith("On battery: 60 Hz")), "single display: rate menus at top level");
                Check(t.Any(x => x.Trim() == "[x] 60 Hz"), "battery rate is ticked");
                Check(t.Contains("[x] Switch this display"), "single display: switching can be turned off from the menu too");

                var many = new FakeHost(Laptop(), ac: true);
                TrayMenu.Build(menu, many);   // rebuild on the same menu, as the app does
                t = MenuTexts(menu.Items);
                Info("");
                foreach (var line in t) Info(line);
                Check(t.Count(x => !x.StartsWith(" ") && (x.Contains("Built-in display ·") || x.Contains("DELL") || x.Contains("LG"))) == 4,
                      "multiple displays: one submenu per display");
                Check(t.Any(x => x.Contains("DELL U2723QE (2) · 60 Hz  (not switched)")), "external monitor shows as not switched");
            }
        }

        // The menu as it appears on screen, with a submenu open
        static void MenuPictures(string dir)
        {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                var host = new FakeHost(new List<DisplayInfo> { Laptop()[0] }, ac: false);
                host.Settings.Theme = theme;
                host.SetRate("internal", false, 165, dynamic: true);
                using (var menu = TrayMenu.Create(host))
                {
                    menu.Show(40, 40);
                    var sub = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text.StartsWith("On battery:"));
                    sub.Select();
                    sub.ShowDropDown();
                    for (int i = 0; i < 40; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    var r = Rectangle.Inflate(Rectangle.Union(menu.Bounds, sub.DropDown.Bounds), 20, 20);
                    using (var bmp = new Bitmap(r.Width, r.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                        bmp.Save(Path.Combine(dir, $"menu-{theme}.png".ToLowerInvariant()), ImageFormat.Png);
                    }
                    Check(sub.DropDown.Visible && sub.DropDown.Renderer is MenuRenderer, $"{theme} menu: submenus drawn the same way");
                    menu.Close();
                }
            }
        }

        static void ThemeTests()
        {
            // Text must stay readable (WCAG AA: 4.5, and 3 for shapes) whatever accent colour is chosen in Windows
            foreach (bool dark in new[] { false, true })
                foreach (var accent in new Color?[] { null, Color.Yellow, Color.FromArgb(40, 40, 40), Color.White, Color.FromArgb(0, 120, 212), Color.FromArgb(255, 140, 0) })
                {
                    var t = Theme.Make(dark, accent);
                    var low = new List<string>();
                    void Need(string what, Color a, Color b, double min) { if (Theme.Ratio(a, b) < min) low.Add($"{what} {Theme.Ratio(a, b):0.0}"); }
                    Need("text on card", t.Text, t.Card, 4.5); Need("text on window", t.Text, t.Back, 4.5);
                    Need("grey text on card", t.SubText, t.Card, 4.5); Need("grey text on window", t.SubText, t.Back, 4.5);
                    Need("link", t.Link, t.Card, 4.5); Need("menu", t.Text, t.Popup, 4.5); Need("grey in menu", t.SubText, t.Popup, 4.5);
                    Need("pointed at", t.PopupHoverText, t.PopupHover, 4.5); Need("drop-down", t.Text, t.Control, 4.5);
                    Need("switch on", t.Accent, t.Card, 3); Need("switch knob", t.AccentText, t.Accent, 3); Need("switch off", t.SwitchBorder, t.Card, 3);
                    Check(low.Count == 0, $"{(dark ? "dark" : "light")}, accent {(accent == null ? "from Windows" : accent.Value.Name)}: readable" + (low.Count > 0 ? " → " + string.Join(", ", low) : ""));
                }
            using (var bmp = new Bitmap(4, 4))
            using (var g = Graphics.FromImage(bmp))
            {
                Theme.Box(g, new Rectangle(0, 0, 0, 0), 4, Color.Red, Color.Red);
                Theme.Box(g, new Rectangle(0, 0, 1, 3), 4, Color.Red, Color.Red, 2);
            }
            Check(true, "a box too small to draw is no error");
            float text = Theme.TextScale();
            Check(text >= 1 && text <= 2.25f, $"Windows' text size read ({text * 100:0}%)");
            Check(Theme.For(AppTheme.Dark).Dark && !Theme.For(AppTheme.Light).Dark || SystemInformation.HighContrast, "Light and Dark override Windows' choice");
        }

        static void WindowTests(string dir)
        {
            foreach (float scale in new[] { 1f, 1.5f })
            {
                foreach (bool about in new[] { false, true })
                foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
                {
                    var host = scale == 1f ? new FakeHost(new List<DisplayInfo> { Laptop()[0] }, ac: false)
                                           : new FakeHost(Laptop(), ac: true);
                    host.Settings.Theme = theme;
                    host.SetRate("internal", false, 165, dynamic: true);   // "Dynamic (165 Hz)" shown and selected
                    long before = GC.GetTotalMemory(true);
                    using (var f = new SettingsForm(host, about, scale))
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.Location = new Point(-20000, -20000);
                        f.ShowInTaskbar = false;
                        f.Show();
                        Application.DoEvents();
                        string name = $"window-{(about ? "about" : "settings")}-{(host.Displays().Count == 1 ? "1display" : "4displays")}-{(int)(scale * 100)}pct-{theme}.png".ToLowerInvariant();
                        using (var bmp = new Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                            bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
                        }
                        Info($"{name}: {f.Width}x{f.Height} px");
                        var clipped = new List<string>();
                        FindClipped(f, clipped);
                        Check(clipped.Count == 0, $"{name}: no clipped controls" + (clipped.Count > 0 ? " → " + string.Join("; ", clipped) : ""));
                        var wa = Screen.PrimaryScreen.WorkingArea;
                        Info($"screen working area {wa.Width}x{wa.Height}");
                        Check(f.Height <= wa.Height && f.Width <= wa.Width, "window fits on the screen");

                        // Exercise the controls like a user would
                        if (!about)
                        {
                            var combos = AllControls(f).OfType<ComboBox>().Where(c => !(c.Items[0] is string)).ToList();
                            var checks = AllControls(f).OfType<CheckBox>().ToList();
                            Check(combos.Count == host.Displays().Count * 2, $"{combos.Count} rate drop-downs for {host.Displays().Count} display(s)");
                            var first = combos[0];
                            first.SelectedIndex = first.Items.Count - 1;   // lowest rate
                            var key = host.Displays()[0].Key;
                            Check(host.Settings.Get(key).PluggedInHz == FakeRates(host.Displays()[0]).Min(), "picking a rate in the window updates the setting");
                            var manage = checks.FirstOrDefault(c => c.Text.StartsWith("Switch this display") && !c.Checked);
                            if (manage != null)
                            {
                                // One line while it's off; its rates appear, in view, when it's switched on
                                int shown = combos.Count(c => c.Visible), h0 = AllControls(f).OfType<Page>().First().Body.Height;
                                Check(shown == host.Settings.Displays.Values.Count(d => d.Managed) * 2, $"rates shown only for switched displays ({shown} lists)");
                                manage.Checked = true;
                                f.RefreshState();
                                Check(combos.Count(c => c.Visible) == shown + 2 && AllControls(f).OfType<Page>().First().Body.Height > h0,
                                      "switching a display on shows its rates");
                                var clipped3 = new List<string>();
                                FindClipped(f, clipped3);
                                Check(clipped3.Count == 0, "…nothing clipped" + (clipped3.Count > 0 ? " → " + string.Join("; ", clipped3) : ""));
                                Check(host.Settings.Displays.Values.Count(d => d.Managed) >= 2, "ticking 'Switch this display' enables it");
                            }
                            var bat = combos[1];
                            Check(bat.Text == "Dynamic (165 Hz)" && bat.Items.Cast<object>().Count(i => i.ToString().StartsWith("Dynamic")) == 2,
                                  $"Dynamic (165 Hz) selected, Dynamic (120 Hz) offered too ({bat.Text})");
                            f.RefreshState();
                            Check(true, "RefreshState after changes");
                            // The colour choice applies at once, and the other page is reached with Ctrl+Tab
                            var colours = AllControls(f).OfType<ComboBox>().First(c => c.Items[0] is string);
                            var was = f.BackColor;
                            colours.SelectedIndex = theme == AppTheme.Dark ? 1 : 2;
                            Check(host.Settings.Theme != theme && f.BackColor != was, "colours change at once when chosen");
                            colours.SelectedIndex = (int)theme;
                            Check(f.BackColor == was, "…and back");
                            Check(AllControls(f).Where(c => c is CheckBox || c is ComboBox).All(c => !string.IsNullOrEmpty(c.AccessibleName)),
                                  "every switch and drop-down has a name for screen readers");
                            // Windows turns Dynamic on outside the app while the window is open: the longer status
                            // line wraps under the drop-downs instead of widening or clipping the window
                            int w0 = f.Width;
                            var d0 = host.Displays()[0];
                            d0.DrrOn = true; d0.PhysicalHz = 120; d0.CurrentHz = 60;
                            f.RefreshState();
                            Application.DoEvents();
                            var clipped2 = new List<string>();
                            FindClipped(f, clipped2);
                            Check(clipped2.Count == 0 && f.Width == w0, $"{name}: longer status line wraps, window width unchanged ({w0} → {f.Width})" +
                                  (clipped2.Count > 0 ? " → " + string.Join("; ", clipped2) : ""));
                            d0.DrrOn = false; d0.PhysicalHz = 0; d0.CurrentHz = 165;
                        }
                        f.Close();
                    }
                    Info($"managed memory delta {(GC.GetTotalMemory(true) - before) / 1024} KB after closing");
                }
            }
            Check(SettingsForm.DiagnosticText(new FakeHost(Laptop(), true)).Contains("rates: 48, 60, 120, 165"), "system info text for bug reports");

            // Example for the README: a laptop with one external monitor, both switched
            var l = Laptop();
            l[0].Width = 2880; l[0].Height = 1800; l[0].CurrentHz = 120;
            l[0].DrrOn = true; l[0].PhysicalHz = 120; l[0].CurrentHz = 60;   // Dynamic on, as Windows reports it
            l[3].CurrentHz = 60;   // the monitor already at its battery rate
            var readme = new FakeHost(new List<DisplayInfo> { l[0], l[3] }, ac: false);
            foreach (var ds in readme.Settings.Displays.Values) { ds.Managed = true; ds.BatteryHz = 60; }
            readme.SetRate("internal", false, 120, dynamic: true);
            WindowStress();

            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                readme.Settings.Theme = theme;
                using (var f = new SettingsForm(readme))
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(20, 0);
                    f.TopMost = true;
                    f.Show();
                    // From the screen, so the title bar and an open list are as the user sees them
                    void Picture(string name)
                    {
                        for (int i = 0; i < 30; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        using (var bmp = new Bitmap(f.Width, f.Height))
                        {
                            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(f.Location, Point.Empty, f.Size);
                            bmp.Save(Path.Combine(dir, $"{name}-{theme}.png".ToLowerInvariant()), ImageFormat.Png);
                        }
                    }
                    Picture("readme-2displays");
                    var list = AllControls(f).OfType<ComboBox>().First();
                    list.Focus();
                    list.DroppedDown = true;
                    Picture("open-list");
                    Check(list.DroppedDown, $"{theme}: drop-down list opens");
                    list.DroppedDown = false;
                    f.Close();
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int which);

        // Windows drawing objects aren't counted by the memory checks: a leak shows only after hours of use
        static (int gdi, int user) Gui()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) return (GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1));
        }

        static void WindowStress()
        {
            var host = new FakeHost(Laptop(), ac: true);
            var open = new List<double>(); var refresh = new List<double>(); var menuMs = new List<double>();
            (int gdi, int user) first = (0, 0);
            for (int i = 0; i < 25; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var f = new SettingsForm(host))
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(0, 0);
                    f.Show();
                    f.Update();
                    open.Add(sw.Elapsed.TotalMilliseconds);
                    // Moved to a monitor with another scaling and back, with a display switched on in between:
                    // controls that were hidden meanwhile must not be left with the old, disposed fonts
                    f.PreviewScale(1.5f); f.Refresh();
                    host.SetManaged(host.Displays()[1].Key, i % 2 == 0);
                    f.RefreshState(); f.Refresh();
                    f.PreviewScale(1f); f.Refresh();
                    host.OnAC = i % 2 == 0;
                    f.RefreshState();
                    f.Update();
                    sw.Restart();
                    f.RefreshState();   // nothing changed: the usual case
                    f.Update();
                    refresh.Add(sw.Elapsed.TotalMilliseconds);
                    if (i == 24)
                    {
                        var area = Screen.FromControl(f).WorkingArea;
                        f.Location = new Point(0, Math.Max(area.Top, area.Bottom - f.Height));
                        host.SetManaged(host.Displays()[2].Key, true);
                        f.RefreshState();
                        Check(f.Bottom <= area.Bottom || f.Top == area.Top, $"growing at the bottom of the screen: stays on it ({f.Bounds}, screen to {area.Bottom})");
                    }
                    f.Close();
                }
                using (var menu = TrayMenu.Create(host))
                {
                    sw.Restart();
                    menu.Show(0, 0);
                    menu.Update();
                    menuMs.Add(sw.Elapsed.TotalMilliseconds);
                    menu.Close();
                    (menu.Tag as Font)?.Dispose();
                }
                if (i == 4) first = Gui();
            }
            var last = Gui();
            string T(List<double> l) => $"first {l[0]:0} ms, then typically {l.Skip(1).OrderBy(x => x).ElementAt(12):0.0} ms";
            Info($"opening the window: {T(open)}; refreshing it unchanged: {T(refresh)}; opening the menu: {T(menuMs)}");
            Check(last.gdi <= first.gdi + 10 && last.user <= first.user + 10,
                  $"no drawing objects leaked by 20 more windows and menus (GDI {first.gdi} → {last.gdi}, USER {first.user} → {last.user})");
        }

        static IEnumerable<Control> AllControls(Control c)
        {
            foreach (Control child in c.Controls)
            {
                yield return child;
                foreach (var g in AllControls(child)) yield return g;
            }
        }

        // A control is clipped if it doesn't fit inside its parent's visible area,
        // or its text needs more room than it was given
        static void FindClipped(Control parent, List<string> found)
        {
            foreach (Control c in parent.Controls)
            {
                if (!c.Visible) continue;
                var area = parent.DisplayRectangle;
                if (parent is Page || parent is Form) area = new Rectangle(Point.Empty, parent.ClientSize);
                bool scrolls = parent is ScrollableControl sc && sc.AutoScroll && sc.VerticalScroll.Visible;
                if (scrolls) _log.AppendLine($"      {parent.GetType().Name} '{Trim(parent.Text)}' scrolls (content {c.Height} px, visible {area.Height} px)");
                if (c.Right > area.Right + 1 || (!scrolls && c.Bottom > area.Bottom + 1))
                    found.Add($"{c.GetType().Name} '{Trim(c.Text)}' {c.Bounds} outside {parent.GetType().Name} {area}");
                if (c is Label && c.Text.Length > 0)
                {
                    var pref = c.GetPreferredSize(new Size(c.Width, 0));
                    if (pref.Width > c.Width + 1 || pref.Height > c.Height + 1)
                        found.Add($"{c.GetType().Name} '{Trim(c.Text)}' needs {pref} has {c.Size}");
                }
                FindClipped(c, found);
            }
        }

        static string Trim(string s) => s == null ? "" : (s.Length > 30 ? s.Substring(0, 30) + "…" : s);
    }
}
