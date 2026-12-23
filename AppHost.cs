// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PowerHz
{
    /// <summary>What the tray menu and settings window need from the running app (faked by --selftest).</summary>
    internal interface IAppHost
    {
        Settings Settings { get; }
        bool OnAC { get; }
        List<DisplayInfo> Displays();
        List<int> Rates(DisplayInfo d);
        /// <summary>Whether Windows 11 Dynamic refresh rate can be used on this display.</summary>
        bool DrrSupported(DisplayInfo d);

        void SetEnabled(bool on);
        void SetManaged(string key, bool on);
        /// <summary>A fixed rate, or with dynamic: Dynamic refresh rate up to hz (the fixed rate is kept as the fallback).</summary>
        void SetRate(string key, bool forAC, int hz, bool dynamic = false);
        void SetNotifications(bool on);
        void SetTheme(AppTheme theme);
        bool StartupEnabled { get; set; }

        void OpenSettings(bool about = false);
        void Exit();
    }

    internal static class AppInfo
    {
        public const string Name = "PowerHz";
        public const string FormerName = "Refresh Rate Switcher";   // up to 1.2.4
        public const string Author = "Noel Chan";
        public const string AuthorUrl = "https://github.com/noelchan127";
        public const string HomeUrl = "https://noelchan127.github.io/";
        public const string RepoUrl = "https://github.com/noelchan127/powerhz";
        public const string ReleasesUrl = RepoUrl + "/releases/latest";
        public const string LicenseUrl = RepoUrl + "/blob/main/LICENSE";
        // Bugs and suggestions: public issues. Security problems: GitHub's private reporting form
        public const string IssuesUrl = RepoUrl + "/issues";
        public const string SecurityUrl = RepoUrl + "/security/advisories/new";
        public const string Copyright = "Copyright © 2026 Noel Chan";
        public const string License = "GNU GPL v3.0 or later";

        // The name Windows files the app's notifications under (installer.nsi removes its registry key)
        public const string NotificationId = "NoelChan.PowerHz";

        // Named objects shared with the installer (installer.nsi uses the same names)
        public const string MutexName = @"Local\PowerHz_SingleInstance";

        public static string Version
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        public static string StateName(bool ac) => ac ? "Plugged in" : "On battery";
    }

    /// <summary>What a display is set to for one power state: a fixed rate, or Dynamic refresh rate.</summary>
    internal readonly struct RateTarget
    {
        public readonly int Hz;        // fixed rate, or the top rate Dynamic goes up to; 0 = not chosen yet
        public readonly bool Dynamic;

        public RateTarget(int hz, bool dynamic) { Hz = hz; Dynamic = dynamic; }

        /// <summary>
        /// Dynamic is used only where it's supported, up to the chosen top rate (or the nearest one the display
        /// has now); otherwise the saved fixed rate (the fallback) is set.
        /// </summary>
        public static RateTarget For(DisplaySettings ds, bool ac, List<int> rates, bool drrSupported)
        {
            int wanted = ds?.Hz(ac) ?? 0;
            if (wanted <= 0) return new RateTarget(0, false);
            var tops = DynamicTops(rates, ds);
            int top = ds.DynamicHz(ac);
            // A chosen top rate that Windows refused falls back to the fixed rate, not to another top rate
            if (ds.Dynamic(ac) && drrSupported && tops.Count > 0 && !ds.DrrRefusedTops.Contains(top))
                return new RateTarget(top > 0 ? NativeDisplay.Nearest(tops, top) : tops[0], true);
            return new RateTarget(NativeDisplay.Nearest(rates, wanted), false);
        }

        /// <summary>The top rates Dynamic can go up to: the display's rates of 120 Hz or more, highest first.</summary>
        public static List<int> DynamicTops(List<int> rates, DisplaySettings ds = null) =>
            rates.Where(r => r >= NativeDisplay.DrrMinHz && (ds == null || !ds.DrrRefusedTops.Contains(r)))
                 .Distinct().OrderByDescending(r => r).ToList();

        /// <summary>Remembered by ApplyCache: different for each fixed rate and for Dynamic.</summary>
        public int Code => Dynamic ? -Hz : Hz;

        public string Text => Dynamic ? $"Dynamic ({Hz} Hz)" : $"{Hz} Hz";

        /// <summary>Short form for the tray tooltip (63 characters at most in all).</summary>
        public string ShortText => Dynamic ? $"Dyn {Hz}" : $"{Hz} Hz";

        /// <summary>
        /// True if the display already shows this. With Dynamic on, Windows reports the lower desktop rate as
        /// current, so the panel's rate is compared: Dynamic up to 120 Hz isn't Dynamic up to 240 Hz.
        /// A fixed rate also checks the panel's rate where Windows reports it: Dynamic can be turned off leaving
        /// the desktop rate (what Windows reports as current) below the panel's.
        /// </summary>
        public bool IsMet(DisplayInfo d) =>
            Dynamic ? d.DrrOn && PanelAt(d, Hz)
                    : !d.DrrOn && d.CurrentHz == Hz && PanelAt(d, Hz);

        /// <summary>The panel runs at about hz, or Windows doesn't report its rate.</summary>
        public static bool PanelAt(DisplayInfo d, int hz) => d.PhysicalHz <= 0 || Math.Abs(d.PhysicalHz - hz) < 1.5;

        /// <summary>The rate Dynamic drops to when nothing moves: 60 Hz, or the lowest rate if there's no 60.</summary>
        public static int BaseHz(List<int> rates) => rates.Contains(60) || rates.Count == 0 ? 60 : rates.Min();
    }
}
