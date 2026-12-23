// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PowerHz
{
    /// <summary>The colours to use: Windows' own choice, or always light or dark.</summary>
    internal enum AppTheme { System = 0, Light = 1, Dark = 2 }

    /// <summary>
    /// The colours of the settings window and tray menu: light, dark, or the user's own in a Windows contrast
    /// theme. Read when the window or menu opens and when Windows reports a change; nothing runs in the tray.
    /// </summary>
    internal sealed class Theme : IEquatable<Theme>
    {
        public bool Dark, HighContrast;
        public Color Back, Card, CardBorder, Line;          // window, cards, lines between rows
        public Color Text, SubText, Disabled, Link;
        public Color Control, ControlHover, ControlBorder;  // drop-downs and buttons
        public Color Popup, PopupHover, PopupHoverText;     // menus and drop-down lists
        public Color Accent, AccentText, SwitchBorder;

        const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

        public static Theme For(AppTheme choice)
        {
            if (SystemInformation.HighContrast) return Contrast();
            return Make(choice == AppTheme.Dark || (choice == AppTheme.System && WindowsIsDark()), null);
        }

        static bool WindowsIsDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(PersonalizeKey))
                    return k?.GetValue("AppsUseLightTheme") is int light && light == 0;
            }
            catch { return false; }
        }

        /// <summary>accent: null = the one chosen in Windows.</summary>
        internal static Theme Make(bool dark, Color? accent)
        {
            var t = dark
                ? new Theme
                {
                    Dark = true,
                    Back = Rgb(0x202020), Card = Rgb(0x2B2B2B), CardBorder = Rgb(0x383838), Line = Rgb(0x3A3A3A),
                    Text = Rgb(0xFFFFFF), SubText = Rgb(0xC0C0C0), Disabled = Rgb(0x7A7A7A),
                    Control = Rgb(0x373737), ControlHover = Rgb(0x404040), ControlBorder = Rgb(0x4C4C4C),
                    Popup = Rgb(0x2C2C2C), PopupHover = Rgb(0x3D3D3D), PopupHoverText = Rgb(0xFFFFFF),
                    SwitchBorder = Rgb(0x9A9A9A),
                }
                : new Theme
                {
                    Back = Rgb(0xF3F3F3), Card = Rgb(0xFCFCFC), CardBorder = Rgb(0xE3E3E3), Line = Rgb(0xEAEAEA),
                    Text = Rgb(0x1B1B1B), SubText = Rgb(0x5D5D5D), Disabled = Rgb(0x9B9B9B),
                    Control = Rgb(0xFFFFFF), ControlHover = Rgb(0xF5F5F5), ControlBorder = Rgb(0xCBCBCB),
                    Popup = Rgb(0xF9F9F9), PopupHover = Rgb(0xEAEAEA), PopupHoverText = Rgb(0x1B1B1B),
                    SwitchBorder = Rgb(0x868686),
                };
            t.Accent = accent ?? WindowsAccent(dark) ?? (dark ? Rgb(0x60CDFF) : Rgb(0x005FB8));
            // An accent close to the card's colour would make switches vanish; black or white on it, whichever reads better
            t.Accent = Readable(t.Accent, t.Card, t.Text, 3);
            t.AccentText = Ratio(Color.White, t.Accent) >= Ratio(Color.Black, t.Accent) ? Color.White : Color.Black;
            t.Link = Readable(t.Accent, t.Card, t.Text, 4.5);
            return t;
        }

        static Theme Contrast() 
        {
            // Fixed values: SystemColors change by themselves with the contrast theme, so two themes read at
            // different times would always look equal and the window wouldn't follow
            Color Now(Color c) => Color.FromArgb(c.ToArgb());
            return new Theme
            {
                HighContrast = true,
            Back = Now(SystemColors.Window), Card = Now(SystemColors.Window), CardBorder = Now(SystemColors.WindowText), Line = Now(SystemColors.WindowText),
            Text = Now(SystemColors.WindowText), SubText = Now(SystemColors.WindowText), Disabled = Now(SystemColors.GrayText), Link = Now(SystemColors.HotTrack),
            Control = Now(SystemColors.Window), ControlHover = Now(SystemColors.Window), ControlBorder = Now(SystemColors.WindowText),
            Popup = Now(SystemColors.Window), PopupHover = Now(SystemColors.Highlight), PopupHoverText = Now(SystemColors.HighlightText),
            Accent = Now(SystemColors.Highlight), AccentText = Now(SystemColors.HighlightText), SwitchBorder = Now(SystemColors.WindowText),
            };
        }

        /// <summary>
        /// The shade of the accent colour Windows' own switches use: a light one on dark, a darker one on light.
        /// The palette holds 8 colours of 4 bytes (R G B x), lightest first.
        /// </summary>
        static Color? WindowsAccent(bool dark)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AccentKey))
                    if (k?.GetValue("AccentPalette") is byte[] p && p.Length >= 32)
                    {
                        int i = (dark ? 1 : 4) * 4;
                        return Color.FromArgb(p[i], p[i + 1], p[i + 2]);
                    }
            }
            catch { }
            return null;
        }

        static Color Rgb(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

        // ------------------------------------------------------------------ readable colours (WCAG contrast)

        static double Lum(Color c)
        {
            double F(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
        }

        internal static double Ratio(Color a, Color b)
        {
            double x = Lum(a), y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        /// <summary>c, moved towards the text colour until it stands out enough from the background.</summary>
        static Color Readable(Color c, Color on, Color text, double ratio)
        {
            for (int i = 0; i <= 10; i++)
            {
                var x = Mix(c, text, i / 10f);
                if (Ratio(x, on) >= ratio) return x;
            }
            return text;
        }

        internal static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public bool Equals(Theme o) =>
            o != null && Dark == o.Dark && HighContrast == o.HighContrast && Back.ToArgb() == o.Back.ToArgb() &&
            Text.ToArgb() == o.Text.ToArgb() && Disabled.ToArgb() == o.Disabled.ToArgb() && AccentText.ToArgb() == o.AccentText.ToArgb() && Accent.ToArgb() == o.Accent.ToArgb() && Link.ToArgb() == o.Link.ToArgb();
        public override bool Equals(object o) => Equals(o as Theme);
        public override int GetHashCode() => Back.ToArgb() ^ Accent.ToArgb();

        // ------------------------------------------------------------------ Windows' part: title bar, corners, scroll bars

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string ids);

        static bool Dwm(IntPtr h, int attribute, int value)
        {
            try { return DwmSetWindowAttribute(h, attribute, ref value, 4) == 0; }
            catch { return false; }   // older Windows: stays as it is
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, int flags);

        /// <summary>Windows' own "Text size" (Settings → Accessibility), 1 to 2.25.</summary>
        internal static float TextScale()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility"))
                    return k?.GetValue("TextScaleFactor") is int percent ? Math.Min(2.25f, Math.Max(1f, percent / 100f)) : 1f;
            }
            catch { return 1f; }
        }

        /// <summary>Title bar in the window's own colour (Windows 11), or just dark or light (Windows 10).</summary>
        public void ApplyToWindow(IntPtr h)
        {
            int dark = Dark ? 1 : 0;
            if (!Dwm(h, 20, dark)) Dwm(h, 19, dark);        // DWMWA_USE_IMMERSIVE_DARK_MODE (19 before Windows 10 2004)
            Dwm(h, 35, HighContrast ? -1 : ColorTranslator.ToWin32(Back));   // DWMWA_CAPTION_COLOR, -1 = default
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x37);   // redraw the frame (Windows 10 doesn't by itself); nothing moves
        }

        /// <summary>Rounded corners for a menu, drawn by Windows 11. False on Windows 10 (square, with our own border).</summary>
        public bool RoundPopup(IntPtr h)
        {
            if (HighContrast)   // the menu's window is reused: back to Windows' own corners and border
            {
                Dwm(h, 33, 0);
                Dwm(h, 34, -1);
                return false;
            }
            if (!Dwm(h, 33, 2)) return false;                   // DWMWA_WINDOW_CORNER_PREFERENCE = round
            Dwm(h, 34, ColorTranslator.ToWin32(CardBorder));    // DWMWA_BORDER_COLOR
            return true;
        }

        /// <summary>Dark or light scroll bars.</summary>
        public void ApplyToScrollBars(IntPtr h)
        {
            try { SetWindowTheme(h, Dark ? "DarkMode_Explorer" : null, null); } catch { }
        }

        // ------------------------------------------------------------------ drawing

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) return p;   // too small to draw: nothing, rather than an error
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>A rounded box with a border inside r.</summary>
        public static void Box(Graphics g, Rectangle r, float radius, Color fill, Color border, float width = 1)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var f = new RectangleF(r.X + width / 2, r.Y + width / 2, r.Width - width, r.Height - width);
            using (var path = Round(f, radius))
            using (var b = new SolidBrush(fill))
            using (var pen = new Pen(border, width))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
        }

        /// <summary>The ring around the control the keyboard is on.</summary>
        public void Focus(Graphics g, Rectangle r, float radius, float scale)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Math.Max(1.5f, 2 * scale);
            using (var path = Round(new RectangleF(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w), radius))
            using (var pen = new Pen(Text, w)) g.DrawPath(pen, path);
        }

        /// <summary>A tick, or a small arrow (right or down), drawn as lines so it's sharp at any size.</summary>
        public static void Glyph(Graphics g, char what, RectangleF r, Color c, float scale)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = r.X + r.Width / 2, y = r.Y + r.Height / 2, u = scale;
            var pts = what == 'v' ? new[] { new PointF(x - 4 * u, y - 2 * u), new PointF(x, y + 2 * u), new PointF(x + 4 * u, y - 2 * u) }
                    : what == '>' ? new[] { new PointF(x - 2 * u, y - 4 * u), new PointF(x + 2 * u, y), new PointF(x - 2 * u, y + 4 * u) }
                                  : new[] { new PointF(x - 5 * u, y), new PointF(x - 1.5f * u, y + 3.5f * u), new PointF(x + 5 * u, y - 3.5f * u) };
            using (var pen = new Pen(c, 1.4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, pts);
        }
    }

    /// <summary>Draws the tray menu and its submenus in the theme's colours.</summary>
    internal sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme _t;
        public Theme Theme => _t;
        readonly bool _rounded;   // Windows draws the corners and border
        public MenuRenderer(Theme t, bool rounded) { _t = t; _rounded = rounded; RoundedEdges = false; }

        static float Scale(ToolStrip s) => s.Font.GetHeight() / 16f;   // Segoe UI 9 pt is 16 px high at 100%

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(_t.Popup)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }   // no strip at the left

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (_rounded) return;
            using (var pen = new Pen(_t.HighContrast ? _t.CardBorder : _t.ControlBorder))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Hot(e.Item)) return;
            float s = Scale(e.ToolStrip);
            int m = (int)(3 * s);
            var r = new Rectangle(m, 0, e.Item.Width - 2 * m, e.Item.Height);
            PowerHz.Theme.Box(e.Graphics, r, 4 * s, _t.PopupHover, _t.PopupHover);
        }

        static bool Hot(ToolStripItem i) => i.Enabled && (i.Selected || i.Pressed);

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // The standard drawing ignores the colour of a disabled item, so draw it here
            var c = Hot(e.Item) ? _t.PopupHoverText : e.Item.Enabled ? _t.Text : _t.SubText;
            var r = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);   // level with the tick and arrow
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, r, c, (e.TextFormat & ~TextFormatFlags.Bottom) | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        // Windows Forms doesn't widen the main menu's margins with high scaling (its submenus' it does): keep the
        // tick and the arrow a little way in from the edges
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            float s = Scale(e.ToolStrip);
            RectangleF r = e.ImageRectangle;
            r.X = Math.Max(r.X, 10 * s - r.Width / 2);
            PowerHz.Theme.Glyph(e.Graphics, 'x', r, Hot(e.Item) ? _t.PopupHoverText : _t.Text, s);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            float s = e.Item?.Owner == null ? 1 : Scale(e.Item.Owner);
            RectangleF r = e.ArrowRectangle;
            if (e.Item != null) r.X = Math.Min(r.X, e.Item.Width - 11 * s - r.Width / 2);
            PowerHz.Theme.Glyph(e.Graphics, '>', r, e.Item != null && Hot(e.Item) ? _t.PopupHoverText : _t.SubText, s);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(_t.Line)) e.Graphics.DrawLine(pen, 0, y, e.Item.Width, y);
        }
    }
}
