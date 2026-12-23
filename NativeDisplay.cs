// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace PowerHz
{
    internal sealed class DisplayInfo
    {
        public string DeviceName;   // GDI name, e.g. \\.\DISPLAY1 – can change between docks/reboots
        public string Key;          // stable ID used to store this display's settings
        public string Name;         // friendly name, e.g. "Built-in display" or "DELL U2723QE"
        public bool IsPrimary;
        public bool IsInternal;
        public int Width, Height, CurrentHz;

        // Raw identity data (from the CCD API) used to build Key
        public bool EdidValid;
        public ushort EdidManufacturer, EdidProduct;
        public uint Connector;
        public int OutputTech;
        public string MonitorPath = "";

        // Windows 11 Dynamic refresh rate (DRR), from the CCD API. Physical = the rate the panel is
        // driven at; virtual = the desktop's base rate, which Windows raises to the physical rate when
        // something moves. Without DRR both are the same. 0 = not reported.
        public bool DrrOn;
        public double PhysicalHz, VirtualHz;
        public uint PathFlags;

        public string ShortDeviceName => (DeviceName ?? "").Replace(@"\\.\", "");

        /// <summary>The rate to show: with Dynamic on, Windows reports the lower desktop rate as current, so the panel's rate.</summary>
        public int ShownHz => DrrOn && PhysicalHz > 0 ? (int)Math.Round(PhysicalHz) : CurrentHz;

        /// <summary>True for an external monitor that reports EDID IDs (its settings are matched by model, then port).</summary>
        public bool IsEdidExternal => !IsInternal && EdidValid;

        /// <summary>Model ID, e.g. "edid:AC10-A0B1". Identical monitors share it.</summary>
        public string ModelKey => $"edid:{EdidManufacturer:X4}-{EdidProduct:X4}";

        /// <summary>The port the monitor is on, e.g. "t10c1" (output technology and connector number).</summary>
        public string Port => $"t{OutputTech}c{Connector}";
    }

    /// <summary>Why Dynamic refresh rate didn't turn on.</summary>
    internal enum DrrFailure
    {
        None,
        Refused,   // Windows refused every request with the panel at the top rate: not available at that rate
        Ignored,   // Windows accepted the request but didn't turn it on (a virtual machine's display does this)
        Busy,      // Windows said "access denied": the display can't be changed right now (lock screen after waking)
        Error,     // anything else (display gone, driver busy…): may work another time
    }

    internal static class NativeDisplay
    {
        // ---------------- user32: DEVMODE / display settings ----------------
        const int ENUM_CURRENT_SETTINGS = -1;
        const int DM_DISPLAYFREQUENCY = 0x400000;
        const int CDS_UPDATEREGISTRY = 0x01;
        const int CDS_TEST = 0x02;
        const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
        const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;
        const int DM_INTERLACED = 0x2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY;
            public int dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

        // ---------------- user32: CCD API (built-in panel, monitor IDs, Dynamic refresh rate) ----------------
        const uint QDC_ONLY_ACTIVE_PATHS = 2;
        const uint QDC_VIRTUAL_MODE_AWARE = 0x10;
        const uint QDC_VIRTUAL_REFRESH_RATE_AWARE = 0x40;          // Windows 11
        const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
        const uint SDC_VALIDATE = 0x40;
        const uint SDC_APPLY = 0x80;
        const uint SDC_SAVE_TO_DATABASE = 0x200;
        const uint SDC_ALLOW_CHANGES = 0x400;
        const uint SDC_VIRTUAL_MODE_AWARE = 0x8000;
        const uint SDC_VIRTUAL_REFRESH_RATE_AWARE = 0x20000;       // Windows 11
        const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
        const uint DISPLAYCONFIG_PATH_SUPPORT_VIRTUAL_MODE = 0x8;   // the path's mode index is split in two halves
        internal const uint DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE = 0x10;   // "Dynamic refresh rate" is on
        const int DISPLAYCONFIG_MODE_INFO_TYPE_TARGET = 2;
        const int ERROR_INSUFFICIENT_BUFFER = 122;
        const int ERROR_ACCESS_DENIED = 5;   // SetDisplayConfig while the lock screen (another desktop) is showing
        const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
        const uint TARGET_NAME_EDID_IDS_VALID = 0x4;
        const int OUTPUT_TECH_LVDS = 6;
        const int OUTPUT_TECH_DISPLAYPORT_EMBEDDED = 11;
        const int OUTPUT_TECH_UDI_EMBEDDED = 13;
        const int OUTPUT_TECH_INTERNAL = unchecked((int)0x80000000);

        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

        [StructLayout(LayoutKind.Sequential)]
        struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

        [StructLayout(LayoutKind.Sequential)]
        struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId; public uint id; public uint modeInfoIdx;
            public int outputTechnology, rotation, scaling;
            public uint refreshNum, refreshDen;
            public int scanLineOrdering; public int targetAvailable; public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DISPLAYCONFIG_PATH_INFO { public DISPLAYCONFIG_PATH_SOURCE_INFO source; public DISPLAYCONFIG_PATH_TARGET_INFO target; public uint flags; }

        // Header, then a union: the target mode's video signal (for its vSync rate) or the source mode
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)] public int infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
            [FieldOffset(16)] public ulong pixelRate;
            [FieldOffset(32)] public uint vSyncNum;
            [FieldOffset(36)] public uint vSyncDen;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public int type; public int size; public LUID adapterId; public uint id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public int type; public int size; public LUID adapterId; public uint id;
            public uint flags;
            public int outputTechnology;
            public ushort edidManufactureId, edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint numModes, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topologyId);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME request);
        [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int DisplayConfigGetTargetInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME request);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint numPaths, [In] DISPLAYCONFIG_PATH_INFO[] paths, uint numModes, [In] DISPLAYCONFIG_MODE_INFO[] modes, uint flags);

        /// <summary>Struct sizes as Windows expects them (checked by --selftest).</summary>
        internal static string StructSizeReport() =>
            $"DEVMODE={Marshal.SizeOf(typeof(DEVMODE))}/220 DISPLAY_DEVICE={Marshal.SizeOf(typeof(DISPLAY_DEVICE))}/840 " +
            $"PATH_INFO={Marshal.SizeOf(typeof(DISPLAYCONFIG_PATH_INFO))}/72 MODE_INFO={Marshal.SizeOf(typeof(DISPLAYCONFIG_MODE_INFO))}/64 " +
            $"SOURCE_NAME={Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME))}/84 TARGET_NAME={Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME))}/420";

        internal static bool StructSizesOk() =>
            Marshal.SizeOf(typeof(DEVMODE)) == 220 && Marshal.SizeOf(typeof(DISPLAY_DEVICE)) == 840 &&
            Marshal.SizeOf(typeof(DISPLAYCONFIG_PATH_INFO)) == 72 && Marshal.SizeOf(typeof(DISPLAYCONFIG_MODE_INFO)) == 64 &&
            Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME)) == 84 && Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME)) == 420;

        static DEVMODE NewDevMode() => new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };

        sealed class TargetInfo
        {
            public bool Internal, EdidValid;
            public ushort Mfg, Prod;
            public uint Connector;
            public int Tech;
            public string Friendly = "", Path = "";
            public uint Flags;
            public double VirtualHz, PhysicalHz;
        }

        static bool IsInternalTech(int tech) =>
            tech == OUTPUT_TECH_INTERNAL || tech == OUTPUT_TECH_DISPLAYPORT_EMBEDDED ||
            tech == OUTPUT_TECH_UDI_EMBEDDED || tech == OUTPUT_TECH_LVDS;

        /// <summary>For each GDI source (\\.\DISPLAYn), the monitor(s) it drives (more than one when duplicated).</summary>
        static Dictionary<string, List<TargetInfo>> GetTargetsBySource()
        {
            var result = new Dictionary<string, List<TargetInfo>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var c = Query(DrrApiAvailable);
                if (c == null) return result;
                var paths = c.Paths;
                for (int i = 0; i < paths.Length; i++)
                {
                    string gdi = SourceName(paths[i]);
                    if (string.IsNullOrEmpty(gdi)) continue;

                    var t = new TargetInfo
                    {
                        Tech = paths[i].target.outputTechnology,
                        Flags = paths[i].flags,
                        VirtualHz = Hz(paths[i].target.refreshNum, paths[i].target.refreshDen),
                        PhysicalHz = c.PhysicalHz(i),
                    };
                    var tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                        size = Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME)),
                        adapterId = paths[i].target.adapterId,
                        id = paths[i].target.id
                    };
                    if (DisplayConfigGetTargetInfo(ref tgt) == 0)
                    {
                        t.Tech = tgt.outputTechnology;
                        t.EdidValid = (tgt.flags & TARGET_NAME_EDID_IDS_VALID) != 0;
                        t.Mfg = tgt.edidManufactureId;
                        t.Prod = tgt.edidProductCodeId;
                        t.Connector = tgt.connectorInstance;
                        t.Friendly = tgt.monitorFriendlyDeviceName ?? "";
                        t.Path = tgt.monitorDevicePath ?? "";
                    }
                    t.Internal = IsInternalTech(t.Tech);

                    if (!result.TryGetValue(gdi, out var list))
                        result[gdi] = list = new List<TargetInfo>();
                    list.Add(t);
                }
            }
            catch { /* CCD API unavailable – displays fall back to GDI names */ }
            return result;
        }

        // ---------------- display configuration (CCD) and Windows 11 Dynamic refresh rate ----------------

        /// <summary>Windows 11 (build 22000+): the only version with Dynamic refresh rate and its API flags.</summary>
        internal static bool DrrApiAvailable
        {
            get
            {
                var v = Environment.OSVersion.Version;
                return Environment.OSVersion.Platform == PlatformID.Win32NT && v.Major >= 10 && v.Build >= 22000;
            }
        }

        // 0xFFFFFFFE/0xFFFFFFFF mean "unspecified" (e.g. a virtual machine's display): reported as 0
        static double Hz(uint num, uint den) => den == 0 || num >= 0xFFFFFFF0u || den >= 0xFFFFFFF0u ? 0 : (double)num / den;

        /// <summary>Microsoft: Dynamic refresh rate needs a display that runs at 120 Hz or more (and supports VRR).</summary>
        internal const int DrrMinHz = 120;

        /// <summary>One snapshot of the active display paths and their modes.</summary>
        sealed class Config
        {
            public DISPLAYCONFIG_PATH_INFO[] Paths;
            public DISPLAYCONFIG_MODE_INFO[] Modes;
            public bool VirtualAware;   // asked with the Windows 11 flags (needed to read Dynamic refresh rate)

            /// <summary>A copy to change for one request (paths and modes are structs, so the arrays copy them).</summary>
            public Config Clone() => new Config
            {
                Paths = (DISPLAYCONFIG_PATH_INFO[])Paths.Clone(),
                Modes = (DISPLAYCONFIG_MODE_INFO[])Modes.Clone(),
                VirtualAware = VirtualAware
            };

            /// <summary>Index of a path's target mode (its physical signal), or -1.</summary>
            public int TargetModeIndex(int path)
            {
                uint idx = Paths[path].target.modeInfoIdx;
                // Split only where Windows says so (virtual-mode-aware query AND the path supports virtual
                // modes): high half = targetModeInfoIdx, low half = desktop image mode. Otherwise a plain index.
                if (VirtualAware && (Paths[path].flags & DISPLAYCONFIG_PATH_SUPPORT_VIRTUAL_MODE) != 0) idx >>= 16;
                return idx < Modes.Length && Modes[idx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? (int)idx : -1;
            }

            public double PhysicalHz(int path)
            {
                int m = TargetModeIndex(path);
                return m < 0 ? 0 : Hz(Modes[m].vSyncNum, Modes[m].vSyncDen);
            }
        }

        /// <summary>
        /// Reads the active display configuration. With virtualAware (Windows 11 only), Windows reports
        /// Dynamic refresh rate; if it refuses those flags, the plain query is used. Null on failure.
        /// The setup can change between the two calls (docking, plugging in, waking): Windows then says
        /// the buffers are too small, so the sizes are asked again.
        /// </summary>
        static Config Query(bool virtualAware)
        {
            uint flags = QDC_ONLY_ACTIVE_PATHS | (virtualAware ? QDC_VIRTUAL_MODE_AWARE | QDC_VIRTUAL_REFRESH_RATE_AWARE : 0);
            for (int attempt = 0; ; attempt++)
            {
                int r = GetDisplayConfigBufferSizes(flags, out uint np, out uint nm);
                if (r == 0)
                {
                    var paths = new DISPLAYCONFIG_PATH_INFO[np];
                    var modes = new DISPLAYCONFIG_MODE_INFO[nm];
                    r = QueryDisplayConfig(flags, ref np, paths, ref nm, modes, IntPtr.Zero);
                    if (r == 0)
                    {
                        Array.Resize(ref paths, (int)np);
                        Array.Resize(ref modes, (int)nm);
                        return new Config { Paths = paths, Modes = modes, VirtualAware = virtualAware };
                    }
                }
                if (r == ERROR_INSUFFICIENT_BUFFER && attempt < 4) continue;
                return virtualAware ? Query(false) : null;
            }
        }

        static string SourceName(DISPLAYCONFIG_PATH_INFO p)
        {
            var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                size = Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME)),
                adapterId = p.source.adapterId,
                id = p.source.id
            };
            return DisplayConfigGetDeviceInfo(ref src) == 0 ? src.viewGdiDeviceName : null;
        }

        /// <summary>The active paths showing this GDI display (more than one when duplicated).</summary>
        static List<int> PathsFor(Config c, string deviceName)
        {
            var list = new List<int>();
            for (int i = 0; i < c.Paths.Length; i++)
                if ((c.Paths[i].flags & DISPLAYCONFIG_PATH_ACTIVE) != 0 &&
                    string.Equals(SourceName(c.Paths[i]), deviceName, StringComparison.OrdinalIgnoreCase))
                    list.Add(i);
            return list;
        }

        static bool Boosted(Config c, List<int> idx) => idx.Count > 0 && idx.All(i => (c.Paths[i].flags & DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE) != 0);
        static bool NotBoosted(Config c, List<int> idx) => idx.All(i => (c.Paths[i].flags & DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE) == 0);

        const uint SetBase = SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_VIRTUAL_MODE_AWARE | SDC_VIRTUAL_REFRESH_RATE_AWARE;

        static int Set(Config c, uint flags) =>
            Timed((flags & SDC_VALIDATE) != 0 ? "check" : "set", () =>
                SetDisplayConfig((uint)c.Paths.Length, c.Paths, (uint)c.Modes.Length, c.Modes, SetBase | flags));

        // How long Windows took for each request of the switch in progress, for "Copy system info"
        static readonly List<string> _steps = new List<string>();
        internal static bool TimeSteps;   // only while switching: not the questions whether Dynamic is possible

        static int Timed(string what, Func<int> request)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int r = request();
            lock (_steps) if (TimeSteps && _steps.Count < 20) _steps.Add($"{what} {sw.ElapsedMilliseconds}");
            return r;
        }

        /// <summary>The requests since the last call, e.g. "check 2, set 1650" (ms).</summary>
        internal static string TakeSteps()
        {
            lock (_steps) { string s = string.Join(", ", _steps); _steps.Clear(); return s; }
        }

        // What the app did with Dynamic refresh rate, for "Copy system info" (and the CI test log).
        // Windows documents DRR only briefly, so this is how a problem on a real laptop can be understood.
        static readonly List<string> _drrLog = new List<string>();
        internal static Action<string> DrrLogSink;
        internal static IReadOnlyList<string> DrrLog { get { lock (_drrLog) return _drrLog.ToList(); } }

        static void Log(string line)
        {
            line = $"{DateTime.Now:HH:mm:ss} {line}";
            lock (_drrLog)
            {
                _drrLog.Add(line);
                if (_drrLog.Count > 40) _drrLog.RemoveAt(0);
            }
            try { DrrLogSink?.Invoke("DRR " + line); } catch { }
        }

        static string Describe(Config c, List<int> idx) => string.Join("; ", idx.Select(i =>
            $"flags 0x{c.Paths[i].flags:X} virtual {c.Paths[i].target.refreshNum}/{c.Paths[i].target.refreshDen} physical " +
            (c.TargetModeIndex(i) >= 0 ? $"{c.Modes[c.TargetModeIndex(i)].vSyncNum}/{c.Modes[c.TargetModeIndex(i)].vSyncDen}" : "?")));

        // How Windows itself sets Dynamic refresh rate (seen on a real DRR laptop, a 120 Hz panel): the
        // BOOST flag on the path, the panel (target mode) at its full rate, and the path's "virtual"
        // desktop rate a whole fraction of it, with the same numerator: 70963300/591360 (120 Hz)
        // physical, 70963300/1182720 (60 Hz) virtual. Windows refuses the flag while the two rates are
        // equal (ERROR_BAD_CONFIGURATION, 1610). Clearing the flag leaves the virtual rate as it was.

        /// <summary>Whole divisors of the panel's rate that give a desktop rate near baseHz, best first (≥ 2).</summary>
        internal static List<int> VirtualDivisors(double physicalHz, int baseHz)
        {
            var list = new List<int>();
            if (physicalHz <= 0 || baseHz <= 0) return new List<int> { 2 };
            int k0 = (int)Math.Round(physicalHz / baseHz);
            foreach (int k in new[] { k0, k0 - 1, k0 + 1, 2 })
                if (k >= 2 && !list.Contains(k)) list.Add(k);
            return list;
        }

        /// <summary>One way of asking Windows: changes the paths of the display, returns extra SetDisplayConfig flags.</summary>
        delegate uint Request(Config c, List<int> idx);

        static Request BoostWithDivisor(int k) => (c, idx) =>
        {
            foreach (int i in idx)
            {
                c.Paths[i].flags |= DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE;
                int m = c.TargetModeIndex(i);
                if (m < 0 || c.Modes[m].vSyncDen == 0) continue;
                // Like Windows: same numerator, denominator × k. If that would overflow, reduce the fraction first.
                uint num = c.Modes[m].vSyncNum, den = c.Modes[m].vSyncDen;
                if (den > uint.MaxValue / (uint)k) { uint g = Gcd(num, den); num /= g; den /= g; }
                if (den > uint.MaxValue / (uint)k) continue;
                c.Paths[i].target.refreshNum = num;
                c.Paths[i].target.refreshDen = den * (uint)k;
            }
            return 0;
        };

        static uint Gcd(uint a, uint b) { while (b != 0) { uint t = a % b; a = b; b = t; } return a == 0 ? 1 : a; }

        static readonly Request BoostOnly = (c, idx) =>
        {
            foreach (int i in idx) c.Paths[i].flags |= DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE;
            return 0;
        };

        /// <param name="allowChanges">Also a last try that lets Windows adjust the request (SDC_ALLOW_CHANGES).
        /// Not for the support check: Windows then accepts it even for monitors without DRR (it drops the flag).</param>
        static List<Request> EnableRequests(Config c, List<int> idx, int baseHz, bool allowChanges)
        {
            double physical = c.PhysicalHz(idx.Count > 0 ? idx[0] : 0);
            var list = VirtualDivisors(physical, baseHz).Select(BoostWithDivisor).ToList();
            list.Add(BoostOnly);
            if (allowChanges)
            {
                var first = BoostWithDivisor(VirtualDivisors(physical, baseHz)[0]);
                list.Add((cc, ii) => first(cc, ii) | SDC_ALLOW_CHANGES);
            }
            return list;
        }

        /// <summary>
        /// Whether Windows can turn on Dynamic refresh rate for this display, asked with a dry run
        /// (SDC_VALIDATE, nothing changes): true if it's on already or Windows accepts it, false if Windows
        /// refuses. Null when the answer would mean nothing: Windows only accepts Dynamic for the rate the
        /// panel runs at, so with the panel below 120 Hz (e.g. a fixed 60 Hz on battery) it always refuses.
        /// </summary>
        public static bool? CheckDrrSupport(string deviceName, int maxHz, int baseHz = 60)
        {
            if (!DrrApiAvailable || maxHz < DrrMinHz) return false;
            try
            {
                var c0 = Query(true);
                if (c0 == null || !c0.VirtualAware) return false;
                var idx0 = PathsFor(c0, deviceName);
                if (idx0.Count == 0) return false;
                if (idx0.Any(i => (c0.Paths[i].flags & DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE) != 0)) return true;
                double physical = c0.PhysicalHz(idx0[0]);
                if (physical < DrrMinHz - 0.5)
                {
                    Log($"{Short(deviceName)} support check: not asked, the panel runs at {physical:0.##} Hz (Windows only answers at 120 Hz or more)");
                    return null;
                }
                // Dry runs change nothing, so each one starts from a copy of the same snapshot
                var answers = new List<int>();
                foreach (var req in EnableRequests(c0, idx0, baseHz, allowChanges: false))
                {
                    var c = c0.Clone();
                    int r = Set(c, SDC_VALIDATE | req(c, idx0));
                    answers.Add(r);
                    if (r == 0) break;
                }
                bool ok = answers.Contains(0);
                // "Access denied" (lock screen, a UAC prompt) is no answer: unknown, asked again later
                if (!ok && answers.Contains(ERROR_ACCESS_DENIED))
                {
                    Log($"{Short(deviceName)} support check at {physical:0.##} Hz: Windows answered {string.Join("/", answers)} (access denied, unknown)");
                    return null;
                }
                Log($"{Short(deviceName)} support check at {physical:0.##} Hz: Windows answered {string.Join("/", answers)} ({(ok ? "supported" : "not supported")})");
                return ok;
            }
            catch (Exception ex) { Log($"{Short(deviceName)} support check failed: {ex.Message}"); return false; }
        }

        static string Short(string deviceName) => (deviceName ?? "").Replace(@"\\.\", "");

        static bool Near(double physicalHz, int hz) => physicalHz <= 0 || Math.Abs(physicalHz - hz) < 1.5;

        /// <summary>
        /// Turns on Dynamic refresh rate up to topHz ("Dynamic (topHz)" in Windows Settings; a monitor can
        /// offer several, e.g. 120 and 240 Hz): the panel runs at topHz and Windows lowers it (to about baseHz)
        /// when nothing on screen moves. First sets the fixed topHz the usual way (turning Dynamic off first if
        /// it's on at another top rate). Each way of asking (see EnableRequests) is checked with a dry run
        /// first and confirmed by reading it back.
        /// Returns null on success, otherwise an error description, with failure saying whether the answer
        /// is final for this top rate (Refused, Ignored) or may change (Error).
        /// </summary>
        public static string EnableDrr(string deviceName, int topHz, int baseHz, out DrrFailure failure)
        {
            failure = DrrFailure.Error;
            if (!DrrApiAvailable) { failure = DrrFailure.Refused; return "Dynamic refresh rate needs Windows 11."; }
            try
            {
                var c0 = Query(true);
                if (c0 == null || !c0.VirtualAware) return "Windows didn't report Dynamic refresh rate for this display.";
                var i0 = PathsFor(c0, deviceName);
                if (i0.Count == 0) return "Display not found.";
                bool boosted = Boosted(c0, i0);
                if (boosted && Near(c0.PhysicalHz(i0[0]), topHz)) { failure = DrrFailure.None; return null; }

                // The panel at the top rate first (fixed, the usual way), as Windows does
                if (boosted || !Near(c0.PhysicalHz(i0[0]), topHz) || (c0.PhysicalHz(i0[0]) <= 0 && GetCurrentRate(deviceName) != topHz))
                {
                    string err = SetFixedRate(deviceName, topHz, boosted);
                    if (err != null) return err;
                    c0 = Query(true);
                    if (c0 == null || !c0.VirtualAware) return "Windows didn't report Dynamic refresh rate for this display.";
                    i0 = PathsFor(c0, deviceName);
                    if (i0.Count == 0) return "Display not found.";
                }
                Log($"{Short(deviceName)} turn on Dynamic {topHz} Hz, before: {Describe(c0, i0)}");

                var codes = new List<string>();
                var requests = EnableRequests(c0, i0, baseHz, allowChanges: true);
                for (int n = 0; n < requests.Count; n++)
                {
                    // A refused dry run changes nothing, so the snapshot is read again only after an apply
                    var c = c0.Clone();
                    uint extra = requests[n](c, i0);
                    int v = Set(c, SDC_VALIDATE | extra);
                    if (v != 0) codes.Add($"check {v}");
                    if (v == ERROR_ACCESS_DENIED) break;   // no change allowed now: the other ways would get the same answer
                    if (v != 0) continue;   // try the next way
                    int r = Set(c, SDC_APPLY | SDC_SAVE_TO_DATABASE | extra);
                    var after = Query(true);
                    var idx2 = after == null ? new List<int>() : PathsFor(after, deviceName);
                    bool ok = after != null && after.VirtualAware && Boosted(after, idx2);
                    Log($"{Short(deviceName)} try {n + 1}: apply {r}, now {(after == null ? "?" : Describe(after, idx2))} → {(ok ? "on" : "not on")}");
                    if (ok) { failure = DrrFailure.None; return null; }
                    codes.Add($"apply {r}");
                    if (after == null || !after.VirtualAware) return "Windows didn't report Dynamic refresh rate for this display.";
                    if (idx2.Count == 0) return "Display not found.";
                    c0 = after; i0 = idx2;
                }
                // The panel was at topHz for all of these, so Windows' refusals are its real answer for that rate
                // "Access denied" says nothing about the display: Windows lets no app change it while the lock
                // screen shows (e.g. just after waking). Never taken as a final no.
                failure = codes.Any(x => x == $"check {ERROR_ACCESS_DENIED}" || x == $"apply {ERROR_ACCESS_DENIED}") ? DrrFailure.Busy
                        : codes.All(x => x.StartsWith("check ")) ? DrrFailure.Refused
                        : codes.All(x => x == "apply 0" || x.StartsWith("check ")) ? DrrFailure.Ignored
                        : DrrFailure.Error;
                Log($"{Short(deviceName)} turning on: {string.Join(", ", codes)} → {failure}");
                return failure == DrrFailure.Busy ? "Windows isn't allowing display changes right now (locked?)."
                     : failure == DrrFailure.Refused ? $"Windows doesn't offer Dynamic refresh rate at {topHz} Hz for this display."
                     : failure == DrrFailure.Ignored ? "Windows doesn't turn on Dynamic refresh rate for this display."
                     : "Windows didn't turn on Dynamic refresh rate (" + string.Join(", ", codes) + ").";
            }
            catch (Exception ex) { Log($"{Short(deviceName)} turning on failed: {ex.Message}"); return "Couldn't turn on Dynamic refresh rate: " + ex.Message; }
        }

        /// <summary>
        /// Sets a fixed rate, turning Dynamic refresh rate off if it's on (drrOn: as last read; false skips
        /// that request). Returns null on success.
        /// While Dynamic is on, Windows reports the lower desktop rate (e.g. 60 Hz) as current, so the rate is
        /// set even if it looks set already (force). To another rate, the rate is set first: if that also ended
        /// Dynamic, it's one mode switch instead of two. Dynamic is then turned off if it's still on, and the
        /// rate set again unless the panel and the desktop both run at it.
        /// </summary>
        public static string SetFixedRate(string deviceName, int hz, bool drrOn = true)
        {
            if (!drrOn || !DrrApiAvailable) return SetRate(deviceName, hz);
            List<int> Paths(Config cfg) => cfg == null || !cfg.VirtualAware ? new List<int>() : PathsFor(cfg, deviceName);
            var c = Query(true);
            var idx = Paths(c);
            // Not Dynamic: one switch. Forced if the panel runs at another rate than Windows reports as current
            // (Dynamic turned off without restoring the desktop rate leaves it that way).
            if (idx.Count == 0 || NotBoosted(c, idx)) return SetRate(deviceName, hz, force: idx.Count > 0 && !Near(c.PhysicalHz(idx[0]), hz));
            if (!Near(c.PhysicalHz(idx[0]), hz))
            {
                string err = SetRate(deviceName, hz, force: true);
                if (err == null) { c = Query(true); idx = Paths(c); }
            }
            if (idx.Count > 0 && !NotBoosted(c, idx))
            {
                string err = DisableDrr(deviceName, c, idx);
                if (err != null) return err;
                c = Query(true); idx = Paths(c);
            }
            bool done = idx.Count > 0 && NotBoosted(c, idx) && Near(c.PhysicalHz(idx[0]), hz) && GetCurrentRate(deviceName) == hz;
            return done ? null : SetRate(deviceName, hz, force: true);
        }

        static string DisableDrr(string deviceName, Config c0, List<int> i0)
        {
            try
            {
                Log($"{Short(deviceName)} turn off Dynamic, before: {Describe(c0, i0)}");
                var codes = new List<string>();
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    // A refused dry run changes nothing, so the snapshot is read again only after an apply
                    var c = c0.Clone();
                    uint extra = attempt == 2 ? SDC_ALLOW_CHANGES : 0;
                    foreach (int i in i0)
                    {
                        c.Paths[i].flags &= ~DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE;
                        // 1st and 3rd try: the desktop rate back to the panel's rate too (2nd: the flag only)
                        int m = c.TargetModeIndex(i);
                        if (attempt != 1 && m >= 0) { c.Paths[i].target.refreshNum = c.Modes[m].vSyncNum; c.Paths[i].target.refreshDen = c.Modes[m].vSyncDen; }
                    }
                    int v = Set(c, SDC_VALIDATE | extra);
                    if (v != 0) { codes.Add($"check {v}"); Log($"{Short(deviceName)} try {attempt + 1}: check {v}"); continue; }
                    int r = Set(c, SDC_APPLY | SDC_SAVE_TO_DATABASE | extra);
                    var after = Query(true);
                    var idx2 = after == null ? new List<int>() : PathsFor(after, deviceName);
                    bool ok = after != null && NotBoosted(after, idx2);
                    Log($"{Short(deviceName)} try {attempt + 1}: apply {r}, now {(after == null ? "?" : Describe(after, idx2))} → {(ok ? "off" : "still on")}");
                    if (ok) return null;
                    codes.Add($"apply {r}");
                    if (after == null || !after.VirtualAware || idx2.Count == 0) break;
                    c0 = after; i0 = idx2;
                }
                return "Windows didn't turn off Dynamic refresh rate (" + string.Join(", ", codes) + ").";
            }
            catch (Exception ex) { Log($"{Short(deviceName)} turning off failed: {ex.Message}"); return "Couldn't turn off Dynamic refresh rate: " + ex.Message; }
        }

        public static List<DisplayInfo> GetDisplays()
        {
            var targets = GetTargetsBySource();
            var list = new List<DisplayInfo>();
            for (uint i = 0; ; i++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;
                var dm = NewDevMode();
                if (!EnumDisplaySettings(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref dm)) continue;

                var info = new DisplayInfo
                {
                    DeviceName = dd.DeviceName,
                    IsPrimary = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
                    Width = dm.dmPelsWidth,
                    Height = dm.dmPelsHeight,
                    CurrentHz = dm.dmDisplayFrequency
                };
                if (targets.TryGetValue(dd.DeviceName, out var ts) && ts.Count > 0)
                {
                    // Duplicated ("mirror") displays share one refresh rate; identify them by the first monitor
                    var main = ts.FirstOrDefault(x => x.Internal) ?? ts[0];
                    info.IsInternal = ts.Any(x => x.Internal);
                    info.EdidValid = main.EdidValid;
                    info.EdidManufacturer = main.Mfg;
                    info.EdidProduct = main.Prod;
                    info.Connector = main.Connector;
                    info.OutputTech = main.Tech;
                    info.MonitorPath = main.Path;
                    info.DrrOn = ts.Any(x => (x.Flags & DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE) != 0);
                    info.PathFlags = main.Flags;
                    info.PhysicalHz = main.PhysicalHz;
                    info.VirtualHz = main.VirtualHz;
                    var names = ts.Select(x => x.Internal ? "Built-in display" : x.Friendly)
                                  .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
                    info.Name = names.Count > 0 ? string.Join(" + ", names) : null;
                }
                list.Add(info);
            }
            AssignKeys(list);
            return list;
        }

        /// <summary>
        /// Gives each display a stable ID so its settings follow the monitor rather than the
        /// \\.\DISPLAYn number (which can change with docks, GPU switching or reboots).
        ///  - built-in panel                      → "internal"
        ///  - external with EDID IDs              → "edid:MMMM-PPPP" (same monitor on any port keeps its settings)
        ///  - two identical external monitors     → "edid:MMMM-PPPP:tTcC" (told apart by connector)
        ///  - no EDID info                        → "path:..." or, failing that, "gdi:DISPLAYn"
        /// These are first guesses: Settings.BindKeys then matches external monitors to the settings
        /// they were saved under, so plugging in a second identical monitor doesn't rename the first.
        /// </summary>
        internal static void AssignKeys(List<DisplayInfo> list)
        {
            int internalCount = list.Count(d => d.IsInternal);
            foreach (var d in list)
            {
                if (d.IsInternal)
                    d.Key = internalCount == 1 ? "internal" : "internal:" + (d.EdidValid ? $"{d.EdidManufacturer:X4}-{d.EdidProduct:X4}:" : "") + d.ShortDeviceName;
                else if (d.EdidValid)
                {
                    string baseKey = d.ModelKey;
                    bool dup = list.Count(o => !o.IsInternal && o.EdidValid &&
                                               o.EdidManufacturer == d.EdidManufacturer && o.EdidProduct == d.EdidProduct) > 1;
                    d.Key = dup ? $"{baseKey}:{d.Port}" : baseKey;
                }
                else if (!string.IsNullOrEmpty(d.MonitorPath))
                    d.Key = "path:" + d.MonitorPath;
                else
                    d.Key = "gdi:" + d.ShortDeviceName;

                if (string.IsNullOrWhiteSpace(d.Name))
                    d.Name = d.IsInternal ? "Built-in display" : "Display " + d.ShortDeviceName.Replace("DISPLAY", "");
            }
            // Two monitors of the same model: number them so they can be told apart in the menu and window
            foreach (var g in list.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            {
                int n = 1;
                foreach (var d in g.OrderBy(x => x.OutputTech).ThenBy(x => x.Connector).ThenBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase))
                    d.Name += $" ({n++})";
            }

            // Last-resort uniqueness guard
            foreach (var g in list.GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var d in g.Skip(1)) d.Key += "#" + d.ShortDeviceName;
        }

        /// <summary>The display whose rate the tray icon shows: built-in panel, else primary, else first.</summary>
        public static DisplayInfo MainDisplay(List<DisplayInfo> displays) =>
            displays.FirstOrDefault(d => d.IsInternal) ?? displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();

        /// <summary>1.1.x setting: "auto" = built-in panel if one exists, else primary display; otherwise a GDI name.</summary>
        public static DisplayInfo ResolveLegacy(List<DisplayInfo> displays, string setting)
        {
            if (displays.Count == 0) return null;
            if (!string.IsNullOrEmpty(setting) && setting != "auto")
            {
                var match = displays.FirstOrDefault(d => d.DeviceName.Equals(setting, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }
            return MainDisplay(displays);
        }

        /// <summary>Refresh rates supported at the display's current resolution and colour depth.</summary>
        public static List<int> GetSupportedRates(string deviceName)
        {
            var cur = NewDevMode();
            if (!EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref cur)) return new List<int>();
            var rates = new SortedSet<int>();
            for (int i = 0; ; i++)
            {
                var dm = NewDevMode();
                if (!EnumDisplaySettings(deviceName, i, ref dm)) break;
                if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight &&
                    dm.dmBitsPerPel == cur.dmBitsPerPel && dm.dmDisplayFrequency > 1 &&
                    (dm.dmDisplayFlags & DM_INTERLACED) == 0)   // interlaced modes (e.g. 30i on TVs) aren't offered
                    rates.Add(dm.dmDisplayFrequency);
            }
            return rates.ToList();
        }

        public static int GetCurrentRate(string deviceName)
        {
            var dm = NewDevMode();
            return EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref dm) ? dm.dmDisplayFrequency : 0;
        }

        /// <summary>Returns null on success, otherwise an error description.</summary>
        /// <param name="force">Set it even if Windows already reports that rate (with Dynamic on, it reports the desktop rate).</param>
        public static string SetRate(string deviceName, int hz, bool force = false)
        {
            var dm = NewDevMode();
            if (!EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref dm)) return "Could not read current display mode.";
            if (dm.dmDisplayFrequency == hz && !force) return null;
            dm.dmDisplayFrequency = hz;
            dm.dmFields = DM_DISPLAYFREQUENCY;

            int test = Timed("check", () => ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero));
            if (test != 0) return Describe(test);
            int r = Timed("set", () => ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero));
            return r == 0 ? null : Describe(r);
        }

        /// <summary>Asks the driver whether a rate would work, without changing anything (used by --selftest).</summary>
        public static string TestRate(string deviceName, int hz)
        {
            var dm = NewDevMode();
            if (!EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref dm)) return "Could not read current display mode.";
            dm.dmDisplayFrequency = hz;
            dm.dmFields = DM_DISPLAYFREQUENCY;
            int test = ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            return test == 0 ? null : Describe(test);
        }

        static string Describe(int code)
        {
            switch (code)
            {
                case 1: return "A restart is required for the change to take effect.";
                case -1: return "The display driver failed the requested mode.";
                case -2: return "The refresh rate is not supported at the current resolution.";
                case -3: return "Unable to write settings to the registry.";
                case -4: return "Invalid flags.";
                case -5: return "Invalid parameter.";
                case -6: return "Windows refused the change for this multi-display setup (DualView).";
                default: return "Display change failed (code " + code + ").";
            }
        }

        /// <summary>Pick the supported rate closest to the wanted one (prefers exact match).</summary>
        public static int Nearest(List<int> rates, int wanted)
        {
            if (rates.Count == 0) return wanted;
            return rates.OrderBy(r => Math.Abs(r - wanted)).ThenByDescending(r => r).First();
        }
    }
}
