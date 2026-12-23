// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PowerHz
{
    /// <summary>Settings for one monitor, keyed by <see cref="DisplayInfo.Key"/>.</summary>
    internal sealed class DisplaySettings
    {
        public string Key;
        public string Name;          // last-known friendly name (for display only)
        public bool Managed;         // false = leave this display alone
        public int PluggedInHz;      // 0 = not chosen
        public int BatteryHz;        // 0 = not chosen yet (e.g. the driver hadn't reported its rates)
        // Windows 11 Dynamic refresh rate for that power state, up to DynamicHz (0 = the highest rate; a
        // monitor can offer several, e.g. Dynamic 120 Hz and Dynamic 240 Hz). The fixed Hz above is kept as
        // the fallback, used when Dynamic isn't available (e.g. Windows refuses it, another PC, Windows 10).
        public bool PluggedInDynamic, BatteryDynamic;
        public int PluggedInDynamicHz, BatteryDynamicHz;
        // Windows has shown Dynamic works here (seen on, or a dry run passed at 120 Hz+). Remembered because
        // Windows can't be asked while the panel runs below 120 Hz, e.g. at a fixed 60 Hz on battery.
        public bool DrrKnown;
        // Windows accepted Dynamic refresh rate for this display but never turned it on: don't offer it
        // again, unless Windows is later seen with it on (e.g. turned on in Windows Settings)
        public bool DrrRefused;
        // Top rates Windows refused Dynamic for on a display where it works at another (e.g. a monitor with
        // Dynamic at 120 and 240 Hz but not at 144 Hz): those choices aren't offered again
        public List<int> DrrRefusedTops = new List<int>();
        public string Port = "";     // external monitors: port last seen on, e.g. "t10c1" ("" = unknown)

        public int Hz(bool ac) => ac ? PluggedInHz : BatteryHz;
        public bool Dynamic(bool ac) => ac ? PluggedInDynamic : BatteryDynamic;
        public int DynamicHz(bool ac) => ac ? PluggedInDynamicHz : BatteryDynamicHz;

        /// <summary>Windows has shown Dynamic works up to this top rate: forget earlier refusals of it.</summary>
        public bool DrrWorked(int topHz)
        {
            bool changed = DrrRefused || !DrrKnown || DrrRefusedTops.Contains(topHz);
            DrrRefused = false; DrrKnown = true; DrrRefusedTops.Remove(topHz);
            return changed;
        }

        /// <summary>
        /// Windows' final no for Dynamic up to topHz: on a display where it's known to work, just that top rate
        /// isn't offered again; on any other display, Dynamic isn't offered at all (until Windows is seen with it on).
        /// </summary>
        public void DrrFailedFor(int topHz)
        {
            if (DrrKnown) { if (!DrrRefusedTops.Contains(topHz)) DrrRefusedTops.Add(topHz); }
            else DrrRefused = true;
        }
    }

    /// <summary>Settings stored per-user in HKCU\Software\PowerHz (moved from HKCU\Software\RefreshRateSwitcher, the app's old name).</summary>
    internal sealed class Settings
    {
        // Overridable so --selftest can use a scratch key and never touch real settings
        public static string KeyPath = @"Software\PowerHz";
        // Where Refresh Rate Switcher (this app's name up to 1.2.4) kept them: moved on first start
        public static string LegacyKeyPath = @"Software\RefreshRateSwitcher";
        const string DisplaysSub = "Displays";
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "PowerHz";
        // Windows' own on/off switch for startup apps (Task Manager → Startup apps, Settings → Apps → Startup)
        const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string BackgroundArg = "--background";

        public bool Enabled = true;
        public bool Notifications = true;
        public AppTheme Theme = AppTheme.System;
        public bool FirstRun = true;
        public readonly Dictionary<string, DisplaySettings> Displays =
            new Dictionary<string, DisplaySettings>(StringComparer.OrdinalIgnoreCase);

        // 1.1.x single-display settings, migrated to the first matching display on load
        bool _hasLegacy;
        int _legacyPluggedIn, _legacyBattery;
        string _legacyDisplay = "auto";

        public DisplaySettings Get(string key) =>
            key != null && Displays.TryGetValue(key, out var d) ? d : null;

        public static Settings Load()
        {
            try { MigrateLegacyKey(); }
            catch (Exception ex) { Program.LogError(ex); }   // the old settings stay where they were

            var s = new Settings();
            using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
            {
                if (k == null) return s;
                s.FirstRun = false;
                s.Enabled = ReadInt(k, "Enabled", 1) != 0;
                s.Notifications = ReadInt(k, "Notifications", 1) != 0;
                int theme = ReadInt(k, "Theme", 0);
                s.Theme = theme == 1 || theme == 2 ? (AppTheme)theme : AppTheme.System;

                using (var dk = k.OpenSubKey(DisplaysSub))
                {
                    if (dk != null)
                    {
                        foreach (var name in dk.GetSubKeyNames())
                        {
                            try
                            {
                                using (var e = dk.OpenSubKey(name))
                                {
                                    if (e == null) continue;
                                    var ds = new DisplaySettings
                                    {
                                        Key = (e.GetValue("Key") as string) ?? name,
                                        Name = (e.GetValue("Name") as string) ?? "",
                                        Managed = ReadInt(e, "Managed", 0) != 0,
                                        PluggedInHz = ReadInt(e, "PluggedInHz", 0),
                                        BatteryHz = ReadInt(e, "BatteryHz", 0),
                                        PluggedInDynamic = ReadInt(e, "PluggedInDynamic", 0) != 0,
                                        BatteryDynamic = ReadInt(e, "BatteryDynamic", 0) != 0,
                                        PluggedInDynamicHz = ReadInt(e, "PluggedInDynamicHz", 0),
                                        BatteryDynamicHz = ReadInt(e, "BatteryDynamicHz", 0),
                                        DrrKnown = ReadInt(e, "DrrKnown", 0) != 0,
                                        DrrRefused = ReadInt(e, "DrrRefused", 0) != 0,
                                        DrrRefusedTops = ReadInts(e, "DrrRefusedRates"),   // test builds' "DrrRefusedTops" could hold a lock-screen refusal: dropped
                                    };
                                    // 1.2.0/1.2.1 didn't save the port, but put it in the ID of identical monitors
                                    ds.Port = (e.GetValue("Port") as string) ?? PortFromKey(ds.Key);
                                    s.Displays[ds.Key] = ds;
                                }
                            }
                            catch { /* an unreadable entry is skipped: the display gets new settings */ }
                        }
                    }
                    else if (k.GetValue("PluggedInHz") != null || k.GetValue("BatteryHz") != null)
                    {
                        // Settings from 1.1.x – kept in the registry (so a downgrade still works) and migrated below
                        s._hasLegacy = true;
                        s._legacyPluggedIn = ReadInt(k, "PluggedInHz", 0);
                        s._legacyBattery = ReadInt(k, "BatteryHz", 0);
                        s._legacyDisplay = (k.GetValue("Display", "auto") as string) ?? "auto";
                    }
                }
            }
            return s;
        }

        /// <summary>
        /// Moves settings saved under the app's old name (Refresh Rate Switcher, up to 1.2.4) to its
        /// own key, once: only if there are no settings under the new name yet. The old key is removed
        /// only after everything was copied; if copying fails, the partial copy is removed instead and
        /// the old settings stay, to be tried again next time. Returns true if settings were moved.
        /// </summary>
        internal static bool MigrateLegacyKey()
        {
            using (var current = Registry.CurrentUser.OpenSubKey(KeyPath))
                if (current != null) return false;
            using (var old = Registry.CurrentUser.OpenSubKey(LegacyKeyPath))
            {
                if (old == null) return false;
                try
                {
                    using (var dest = Registry.CurrentUser.CreateSubKey(KeyPath)) CopyTree(old, dest);
                }
                catch
                {
                    try { Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false); } catch { }
                    throw;
                }
            }
            Registry.CurrentUser.DeleteSubKeyTree(LegacyKeyPath, false);
            return true;
        }

        static void CopyTree(RegistryKey from, RegistryKey to)
        {
            foreach (var name in from.GetValueNames())
            {
                // A value .NET can't read back (e.g. REG_NONE, or hand-edited) is skipped, not the whole move
                object v;
                RegistryValueKind kind;
                try { v = from.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); kind = from.GetValueKind(name); }
                catch { continue; }
                if (v == null || kind == RegistryValueKind.Unknown || kind == RegistryValueKind.None) continue;
                to.SetValue(name, v, kind);
            }
            foreach (var sub in from.GetSubKeyNames())
                using (var f = from.OpenSubKey(sub))
                using (var t = to.CreateSubKey(sub))
                    if (f != null) CopyTree(f, t);
        }

        /// <summary>A comma-separated list of numbers; anything unreadable is left out.</summary>
        static List<int> ReadInts(RegistryKey k, string name)
        {
            var list = new List<int>();
            foreach (var part in (k.GetValue(name) as string ?? "").Split(','))
                if (int.TryParse(part.Trim(), out int n) && n > 0 && !list.Contains(n)) list.Add(n);
            return list;
        }

        /// <summary>A number from the registry; a missing, damaged or hand-edited value gives the default.</summary>
        internal static int ReadInt(RegistryKey k, string name, int fallback)
        {
            try
            {
                var v = k.GetValue(name);
                if (v is int i) return i;
                if (v is long l && l >= int.MinValue && l <= int.MaxValue) return (int)l;
                if (v is string str && int.TryParse(str.Trim(), out int p)) return p;
            }
            catch { }
            return fallback;
        }

        /// <summary>Load, or start from defaults if the saved settings can't be read at all (logged).</summary>
        public static Settings LoadOrDefaults()
        {
            try { return Load(); }
            catch (Exception ex)
            {
                Program.LogError(ex);
                return new Settings { FirstRun = false };
            }
        }

        public void Save()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                k.SetValue("Enabled", Enabled ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("Notifications", Notifications ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("Theme", (int)Theme, RegistryValueKind.DWord);
                using (var dk = k.CreateSubKey(DisplaysSub))
                {
                    foreach (var ds in Displays.Values)
                    {
                        using (var e = dk.CreateSubKey(SubKeyName(ds.Key)))
                        {
                            e.SetValue("Key", ds.Key, RegistryValueKind.String);
                            e.SetValue("Name", ds.Name ?? "", RegistryValueKind.String);
                            e.SetValue("Managed", ds.Managed ? 1 : 0, RegistryValueKind.DWord);
                            e.SetValue("PluggedInHz", ds.PluggedInHz, RegistryValueKind.DWord);
                            e.SetValue("BatteryHz", ds.BatteryHz, RegistryValueKind.DWord);
                            e.SetValue("PluggedInDynamic", ds.PluggedInDynamic ? 1 : 0, RegistryValueKind.DWord);
                            e.SetValue("BatteryDynamic", ds.BatteryDynamic ? 1 : 0, RegistryValueKind.DWord);
                            e.SetValue("PluggedInDynamicHz", ds.PluggedInDynamicHz, RegistryValueKind.DWord);
                            e.SetValue("BatteryDynamicHz", ds.BatteryDynamicHz, RegistryValueKind.DWord);
                            e.SetValue("DrrKnown", ds.DrrKnown ? 1 : 0, RegistryValueKind.DWord);
                            e.SetValue("DrrRefused", ds.DrrRefused ? 1 : 0, RegistryValueKind.DWord);
                            e.SetValue("DrrRefusedRates", string.Join(",", ds.DrrRefusedTops), RegistryValueKind.String);
                            try { e.DeleteValue("DrrRefusedTops", false); } catch { }
                            e.SetValue("Port", ds.Port ?? "", RegistryValueKind.String);
                        }
                    }
                }
            }
            FirstRun = false;
        }

        // Registry key names can't contain '\' and are limited to 255 characters
        static string SubKeyName(string key)
        {
            var n = key.Replace('\\', '/');
            if (n.Length > 200) n = n.Substring(0, 160) + "~" + ((uint)StableHash(key)).ToString("X8");
            return n;
        }

        static int StableHash(string s)
        {
            unchecked { int h = 23; foreach (char c in s) h = h * 31 + char.ToUpperInvariant(c); return h; }
        }

        // "edid:AC10-A0B1:t10c1#DISPLAY3" → model "edid:AC10-A0B1", port "t10c1"
        static string[] KeyParts(string key) => (key ?? "").Split('#')[0].Split(':');

        internal static string ModelFromKey(string key)
        {
            var p = KeyParts(key);
            return p.Length >= 2 && p[0].Equals("edid", StringComparison.OrdinalIgnoreCase) ? "edid:" + p[1] : null;
        }

        internal static string PortFromKey(string key)
        {
            var p = KeyParts(key);
            return p.Length >= 3 && ModelFromKey(key) != null ? p[2] : "";
        }

        /// <summary>
        /// Points each external monitor at the settings it was saved under, so a monitor keeps its
        /// identity when an identical one is plugged in or unplugged. Monitors of the same model are
        /// matched by the port they were last seen on. Whatever is left over is paired up in a fixed
        /// order: ports in order, saved settings with an unknown port (saved by 1.2.1 or earlier for a
        /// lone monitor) first, then by ID. So a lone monitor on a new port or dock keeps its settings,
        /// and a second identical monitor gets new settings instead of taking over the first one's.
        /// Two monitors with the same model and no serial number can only be told apart by port:
        /// swap their cables and they swap settings.
        /// Updates each display's Key; returns true if a saved port changed (settings need saving).
        /// </summary>
        public bool BindKeys(List<DisplayInfo> displays)
        {
            bool changed = false;
            var cmp = StringComparer.OrdinalIgnoreCase;
            var used = new HashSet<string>(displays.Where(d => !d.IsEdidExternal).Select(d => d.Key), cmp);

            foreach (var group in displays.Where(d => d.IsEdidExternal).GroupBy(d => d.ModelKey, cmp))
            {
                var connected = group.OrderBy(d => d.OutputTech).ThenBy(d => d.Connector)
                                     .ThenBy(d => d.DeviceName, cmp).ToList();
                var saved = Displays.Values.Where(r => cmp.Equals(ModelFromKey(r.Key), group.Key) && !used.Contains(r.Key))
                                    .OrderBy(r => string.IsNullOrEmpty(r.Port) ? 0 : 1)
                                    .ThenBy(r => r.Key, cmp).ToList();
                var match = new Dictionary<DisplayInfo, DisplaySettings>();

                foreach (var d in connected)            // 1. same model, same port
                {
                    var r = saved.FirstOrDefault(x => !string.IsNullOrEmpty(x.Port) && cmp.Equals(x.Port, d.Port));
                    if (r != null) { match[d] = r; saved.Remove(r); }
                }
                foreach (var d in connected)            // 2. leftovers, in a fixed order
                {
                    if (match.ContainsKey(d) || saved.Count == 0) continue;
                    match[d] = saved[0]; saved.RemoveAt(0);
                }

                foreach (var d in connected)
                {
                    if (match.TryGetValue(d, out var r))
                    {
                        d.Key = r.Key;
                        if (!cmp.Equals(r.Port ?? "", d.Port)) { r.Port = d.Port; changed = true; }
                    }
                    else
                    {
                        // Not seen before: plain model ID if it's free, otherwise model + port
                        string k = group.Key;
                        if (Displays.ContainsKey(k) || used.Contains(k)) k = group.Key + ":" + d.Port;
                        for (int n = 2; Displays.ContainsKey(k) || used.Contains(k); n++) k = $"{group.Key}:{d.Port}#{n}";
                        d.Key = k;
                    }
                    used.Add(d.Key);
                }
            }
            return changed;
        }

        static int SuggestedBattery(List<int> rates) => rates.Contains(60) ? 60 : rates.Min();

        /// <summary>
        /// Creates settings for displays seen for the first time. Returns true if anything was added.
        ///  - 1.1.x settings are carried over to the display that version controlled.
        ///  - New built-in panels (or the main display of a PC without one) are switched automatically:
        ///    highest rate when plugged in, 60 Hz (or the lowest rate) on battery. A display that supports
        ///    Windows 11 Dynamic refresh rate gets Dynamic on battery instead: smooth when something moves,
        ///    a low rate when nothing does.
        ///  - New external monitors get the same suggested rates but are left alone until ticked,
        ///    so plugging in a monitor never changes its rate unexpectedly.
        ///  - A rate still 0 (the driver reported no rates yet, e.g. right after docking or waking)
        ///    is filled in once rates are reported. A rate that was chosen is never replaced.
        /// </summary>
        public bool EnsureDisplays(List<DisplayInfo> displays, Func<DisplayInfo, List<int>> ratesFor,
                                   Func<DisplayInfo, bool> drrFor = null)
        {
            bool changed = false;
            DisplayInfo legacyTarget = _hasLegacy ? NativeDisplay.ResolveLegacy(displays, _legacyDisplay) : null;
            var main = NativeDisplay.MainDisplay(displays);
            bool anyInternal = displays.Any(d => d.IsInternal);
            bool noSettingsYet = Displays.Count == 0;

            foreach (var d in displays)
            {
                var existing = Get(d.Key);
                if (existing != null)
                {
                    if (!string.IsNullOrEmpty(d.Name) && existing.Name != d.Name) { existing.Name = d.Name; changed = true; }
                    if (existing.PluggedInHz <= 0 || existing.BatteryHz <= 0)
                    {
                        var late = ratesFor(d) ?? new List<int>();
                        if (late.Count > 0)
                        {
                            if (existing.PluggedInHz <= 0) existing.PluggedInHz = late.Max();
                            if (existing.BatteryHz <= 0)
                            {
                                existing.BatteryHz = SuggestedBattery(late);
                                existing.BatteryDynamic |= drrFor != null && drrFor(d);
                            }
                            changed = true;
                        }
                    }
                    continue;
                }

                var rates = ratesFor(d) ?? new List<int>();
                var ds = new DisplaySettings
                {
                    Key = d.Key,
                    Name = d.Name,
                    PluggedInHz = rates.Count > 0 ? rates.Max() : 0,
                    BatteryHz = rates.Count > 0 ? SuggestedBattery(rates) : 0,
                    Port = d.IsEdidExternal ? d.Port : "",
                };
                // The battery rate (60 Hz) stays as the fallback if Windows won't turn Dynamic on
                if (rates.Count > 0 && drrFor != null && drrFor(d)) ds.BatteryDynamic = true;

                if (legacyTarget != null && d == legacyTarget)
                {
                    ds.Managed = true;
                    if (_legacyPluggedIn > 0) ds.PluggedInHz = _legacyPluggedIn;
                    if (_legacyBattery > 0) ds.BatteryHz = _legacyBattery;
                }
                else if (_hasLegacy)
                    ds.Managed = false;   // 1.1.x only ever controlled one display
                else
                    ds.Managed = d.IsInternal || (!anyInternal && d == main && noSettingsYet);

                Displays[d.Key] = ds;
                changed = true;
            }
            if (legacyTarget != null) _hasLegacy = false;   // migrated
            return changed;
        }

        // ---------- Start with Windows (per-user Run key, no admin needed) ----------
        static string StartupCommand => "\"" + Application.ExecutablePath + "\" " + BackgroundArg;

        /// <summary>
        /// On only if the Run entry points at this copy and Windows' Startup apps switch isn't off.
        /// Turning it on also clears that switch; turning it off removes both.
        /// </summary>
        public static bool StartupEnabled
        {
            get
            {
                var v = RunValue();
                return !string.IsNullOrEmpty(v) &&
                       v.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0 &&
                       !DisabledInWindows(ApprovedValue());
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (value) k.SetValue(RunValueName, StartupCommand);
                    else k.DeleteValue(RunValueName, false);
                }
                // No entry here means "enabled" to Windows; an old "disabled" one would keep it off
                using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath, true))
                    a?.DeleteValue(RunValueName, false);
            }
        }

        /// <summary>Rewrites an out-of-date Run entry. Leaves Windows' Startup apps switch as the user set it.</summary>
        public static void RepairStartupEntry()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                k.SetValue(RunValueName, StartupCommand);
        }

        /// <summary>
        /// Windows stores the Startup apps switch as 12 bytes; an odd first byte (3, 7…) means it was
        /// turned off, an even one (2, 6) or no value means on.
        /// </summary>
        internal static bool DisabledInWindows(byte[] approved) => approved != null && approved.Length > 0 && (approved[0] & 1) != 0;

        static byte[] ApprovedValue()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath))
                    return k?.GetValue(RunValueName) as byte[];
            }
            catch { return null; }
        }

        /// <summary>
        /// True if a Run entry exists but is out of date: it points at a different path (exe was moved)
        /// or lacks --background (written by 1.1.x, would open the settings window at every sign-in).
        /// </summary>
        public static bool StartupEntryNeedsRepair
        {
            get
            {
                var v = RunValue();
                return !string.IsNullOrEmpty(v) &&
                       (v.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) < 0 ||
                        v.IndexOf(BackgroundArg, StringComparison.OrdinalIgnoreCase) < 0);
            }
        }

        static string RunValue()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                return k?.GetValue(RunValueName) as string;
        }
    }
}
