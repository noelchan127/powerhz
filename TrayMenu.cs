// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PowerHz
{
    /// <summary>Builds the tray icon's right-click menu. Rebuilt each time it opens, so it's always current.</summary>
    internal static class TrayMenu
    {
        /// <summary>The tray icon's menu, filled in each time it opens.</summary>
        public static ContextMenuStrip Create(IAppHost host)
        {
            var menu = new ContextMenuStrip();
            menu.Opening += (s, e) =>
            {
                Look(menu, host);
                Build(menu, host);
                float scale = menu.Font.GetHeight() / 16f;   // 1 at 100% scaling
                int v = (int)Math.Round(4 * scale);
                menu.Padding = new Padding(menu.Padding.Left, v, menu.Padding.Right, v);
                foreach (ToolStripItem it in menu.Items) Style(it, menu, scale);
                // Windows Forms cancels opening a menu that was still empty at this point: without this, the
                // first click on the tray icon after every start did nothing
                e.Cancel = false;
            };
            return menu;
        }

        /// <summary>Light or dark, read each time it opens.</summary>
        static void Look(ContextMenuStrip menu, IAppHost host)
        {
            var t = Theme.For(host.Settings.Theme);
            menu.BackColor = t.Popup;
            menu.Renderer = new MenuRenderer(t, t.RoundPopup(menu.Handle));
        }

        // A little more room per entry than Windows Forms gives, and rounded submenus like the menu itself
        static void Style(ToolStripItem item, ContextMenuStrip menu, float scale)
        {
            if (!(item is ToolStripMenuItem m)) return;
            int v = (int)Math.Round(3 * scale);
            m.Padding = new Padding(0, v, 0, v);
            if (!m.HasDropDownItems) return;
            m.DropDown.Font = menu.Font;   // not bold like the entry it belongs to
            m.DropDown.Padding = menu.Padding;
            m.DropDown.Opening += (s, e) =>
            {
                if (s is ToolStripDropDown d && item.Owner?.Renderer is MenuRenderer r) r.Theme.RoundPopup(d.Handle);
            };
            foreach (ToolStripItem it in m.DropDownItems) Style(it, menu, scale);
        }

        public static void Build(ContextMenuStrip menu, IAppHost host)
        {
            // Dispose the previous items so their handles/images don't accumulate
            var old = menu.Items.Cast<ToolStripItem>().ToList();
            menu.Items.Clear();
            foreach (var it in old) it.Dispose();

            var bold = menu.Tag as Font;
            if (bold == null || bold.Size != menu.Font.Size || bold.Name != menu.Font.Name)   // first time, or Windows' text size changed
            {
                bold?.Dispose();
                menu.Tag = bold = new Font(menu.Font, FontStyle.Bold);
            }

            var s = host.Settings;
            var displays = host.Displays();
            bool ac = host.OnAC;
            var main = NativeDisplay.MainDisplay(displays);

            string headerText = displays.Count <= 1
                ? $"{AppInfo.StateName(ac)} · now {Now(main)}"
                : $"{AppInfo.StateName(ac)} · {displays.Count} displays";
            menu.Items.Add(new ToolStripMenuItem(headerText) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());

            var settingsItem = new ToolStripMenuItem("Settings…") { Font = bold };
            settingsItem.Click += (o, e) => host.OpenSettings();
            menu.Items.Add(settingsItem);
            menu.Items.Add(new ToolStripSeparator());

            var enabled = new ToolStripMenuItem("Auto-switch enabled") { Checked = s.Enabled };
            enabled.Click += (o, e) => host.SetEnabled(!s.Enabled);
            menu.Items.Add(enabled);

            if (displays.Count == 1)
            {
                var d = displays[0];
                var ds = s.Get(d.Key);
                var rates = host.Rates(d);
                if (ds != null)
                {
                    bool managed = ds.Managed;
                    var manage = new ToolStripMenuItem("Switch this display") { Checked = managed };
                    manage.Click += (o, e) => host.SetManaged(d.Key, !managed);
                    menu.Items.Add(manage);
                }
                menu.Items.Add(RateMenu("Plugged in", true, d, ds, rates, ac, host, bold));
                menu.Items.Add(RateMenu("On battery", false, d, ds, rates, ac, host, bold));
            }
            else if (displays.Count > 1)
            {
                foreach (var d in displays)
                {
                    var ds = s.Get(d.Key);
                    bool managed = ds != null && ds.Managed;
                    var sub = new ToolStripMenuItem($"{d.Name.Replace("&", "&&")} · {Now(d)}" + (managed ? "" : "  (not switched)"));
                    var manage = new ToolStripMenuItem("Switch this display") { Checked = managed };
                    string key = d.Key;
                    manage.Click += (o, e) => host.SetManaged(key, !managed);
                    sub.DropDownItems.Add(manage);
                    sub.DropDownItems.Add(new ToolStripSeparator());
                    var rates = host.Rates(d);
                    sub.DropDownItems.Add(RateMenu("Plugged in", true, d, ds, rates, ac, host, bold));
                    sub.DropDownItems.Add(RateMenu("On battery", false, d, ds, rates, ac, host, bold));
                    menu.Items.Add(sub);
                }
            }
            else
                menu.Items.Add(new ToolStripMenuItem("No displays found") { Enabled = false });

            menu.Items.Add(new ToolStripSeparator());

            bool startup = false;
            try { startup = host.StartupEnabled; } catch { }
            var startItem = new ToolStripMenuItem("Start with Windows") { Checked = startup };
            startItem.Click += (o, e) => host.StartupEnabled = !startup;
            menu.Items.Add(startItem);

            var notifItem = new ToolStripMenuItem("Show notifications") { Checked = s.Notifications };
            notifItem.Click += (o, e) => host.SetNotifications(!s.Notifications);
            menu.Items.Add(notifItem);

            menu.Items.Add(new ToolStripSeparator());
            var about = new ToolStripMenuItem("About");
            about.Click += (o, e) => host.OpenSettings(about: true);
            menu.Items.Add(about);
            var exit = new ToolStripMenuItem("Exit");
            exit.Click += (o, e) => host.Exit();
            menu.Items.Add(exit);
        }

        static string Now(DisplayInfo d) => d == null ? "0 Hz" : d.DrrOn ? $"Dynamic {d.ShownHz} Hz" : $"{d.CurrentHz} Hz";

        static ToolStripMenuItem RateMenu(string title, bool forAC, DisplayInfo d, DisplaySettings ds,
                                          List<int> rates, bool onAC, IAppHost host, Font bold)
        {
            bool drr = rates.Count > 0 && host.DrrSupported(d);
            var target = RateTarget.For(ds, forAC, rates, drr);
            var m = new ToolStripMenuItem($"{title}: {(target.Hz > 0 ? target.Text : "not set")}");
            if (forAC == onAC) m.Font = bold;   // highlight the active power state

            if (rates.Count == 0)
                m.DropDownItems.Add(new ToolStripMenuItem("No rates reported by driver") { Enabled = false });

            string key = d.Key;
            if (drr)   // one "Dynamic (n Hz)" per top rate of 120 Hz or more, like Windows Settings
                foreach (int top in RateTarget.DynamicTops(rates, ds))
                {
                    int value = top;
                    bool current = d.DrrOn && new RateTarget(top, true).IsMet(d);
                    var dyn = new ToolStripMenuItem($"Dynamic ({top} Hz)" + (current ? "   (current)" : ""))
                    { Checked = target.Hz > 0 && target.Dynamic && target.Hz == top };
                    dyn.Click += (o, e) => host.SetRate(key, forAC, value, dynamic: true);
                    m.DropDownItems.Add(dyn);
                }
            foreach (int hz in rates.OrderByDescending(r => r))
            {
                int value = hz;
                var it = new ToolStripMenuItem($"{hz} Hz" + (!d.DrrOn && hz == d.CurrentHz ? "   (current)" : ""))
                { Checked = target.Hz > 0 && !target.Dynamic && hz == target.Hz };
                it.Click += (o, e) => host.SetRate(key, forAC, value);
                m.DropDownItems.Add(it);
            }
            return m;
        }
    }
}
