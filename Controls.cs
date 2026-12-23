// PowerHz
// Copyright (C) 2026 Noel Chan
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PowerHz
{
    // The settings window's controls. Each is a standard Windows Forms control that only draws itself
    // differently, so keyboard use, focus and screen readers work as in any other window.

    /// <summary>A control that takes its size from the scale and its font, and its colours from the theme.</summary>
    internal interface IThemed
    {
        void Fit(float scale);
        void SetTheme(Theme t);
    }

    /// <summary>An on/off switch. Text is its name for screen readers; it shows only "On" or "Off".</summary>
    internal sealed class Switch : CheckBox, IThemed
    {
        Theme _t;
        float _s = 1;
        (float, Font) _fitted;
        bool _hot;

        public Switch(string name)
        {
            Text = name;
            AccessibleName = name;
            AutoSize = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        public void SetTheme(Theme t) { _t = t; BackColor = t.Card; Invalidate(); }

        public void Fit(float s)
        {
            if (_fitted == (s, Font)) return;
            _fitted = (s, Font);
            _s = s;
            int text = Math.Max(TextRenderer.MeasureText("Off", Font).Width, TextRenderer.MeasureText("On", Font).Width);
            Size = new Size(text + (int)(57 * s), (int)(28 * s));   // room for the focus ring around the word
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_t == null) return;
            var g = e.Graphics;
            g.Clear(BackColor);
            float w = 40 * _s, h = 20 * _s;
            var pill = new Rectangle((int)(Width - w - 4 * _s), (int)((Height - h) / 2), (int)w, (int)h);
            var word = new Rectangle(0, 0, pill.X - (int)(6 * _s), Height);
            TextRenderer.DrawText(g, Checked ? "On" : "Off", Font, word, Enabled ? _t.Text : _t.Disabled,
                                  TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

            Color line = !Enabled ? _t.Disabled : _t.SwitchBorder;
            Color fill = !Checked ? (_hot ? _t.ControlHover : _t.Card) : !Enabled ? _t.Disabled : _hot ? Theme.Mix(_t.Accent, _t.Card, 0.12f) : _t.Accent;
            Theme.Box(g, pill, h / 2, fill, Checked ? fill : line, Math.Max(1, _s));
            float k = (_hot && Enabled ? 14 : 12) * _s, inset = (h - k) / 2;
            using (var b = new SolidBrush(Checked ? (Enabled ? _t.AccentText : _t.Card) : line))
                g.FillEllipse(b, Checked ? pill.Right - inset - k : pill.X + inset, pill.Y + inset, k, k);
            if (Focused && ShowFocusCues) _t.Focus(g, ClientRectangle, 4 * _s, _s);
        }
    }

    /// <summary>A drop-down list.</summary>
    internal sealed class DropDown : ComboBox, IThemed
    {
        Theme _t;
        float _s = 1;
        (float, Font) _fitted;
        bool _hot;

        public DropDown(string name)
        {
            AccessibleName = name;
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            MaxDropDownItems = 14;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct COMBOBOXINFO
        {
            public int cbSize;
            public int l1, t1, r1, b1, l2, t2, r2, b2;
            public int stateButton;
            public IntPtr hwndCombo, hwndItem, hwndList;
        }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo, ref COMBOBOXINFO info);

        public void SetTheme(Theme t)
        {
            _t = t;
            BackColor = t.Popup;   // the list's background; the box itself is drawn below
            ForeColor = t.Text;
            if (IsHandleCreated) ThemeList();
            Invalidate();
        }

        void ThemeList()
        {
            var i = new COMBOBOXINFO { cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO)) };
            if (_t != null && GetComboBoxInfo(Handle, ref i) && i.hwndList != IntPtr.Zero) _t.ApplyToScrollBars(i.hwndList);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ThemeList(); }

        public void Fit(float s)
        {
            if (_fitted == (s, Font)) return;   // the entries never change after this (a new list gets a new control)
            _fitted = (s, Font);
            _s = s;
            int widest = 0;
            foreach (var it in Items) widest = Math.Max(widest, TextRenderer.MeasureText(it.ToString(), Font).Width);
            int item = (int)(26 * s), width = Math.Max((int)(168 * s), widest + (int)(48 * s));
            if (ItemHeight != item) ItemHeight = item;
            if (Width != width) Width = width;
            if (DropDownWidth != width) DropDownWidth = width;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // The mouse wheel over a closed list scrolls the window; it must not change the rate
        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x20A;
            if (m.Msg == WM_MOUSEWHEEL && !DroppedDown && Parent != null)
            {
                SendMessage(Parent.Handle, m.Msg, m.WParam, m.LParam);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_t == null) return;
            var g = e.Graphics;
            g.Clear(_t.Card);
            var r = ClientRectangle;
            Theme.Box(g, r, 4 * _s, !Enabled ? _t.Card : _hot ? _t.ControlHover : _t.Control, Enabled ? _t.ControlBorder : _t.CardBorder, Math.Max(1, (int)_s));
            int arrow = (int)(30 * _s);
            var text = new Rectangle((int)(9 * _s), 0, r.Width - (int)(9 * _s) - arrow, r.Height);
            TextRenderer.DrawText(g, SelectedItem?.ToString() ?? "", Font, text, Enabled ? _t.Text : _t.Disabled,
                                  TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Theme.Glyph(g, 'v', new RectangleF(r.Right - arrow, 0, arrow, r.Height), Enabled ? _t.SubText : _t.Disabled, _s);
            if (Focused && ShowFocusCues) _t.Focus(g, r, 4 * _s, _s);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (_t == null) return;
            if ((e.State & DrawItemState.ComboBoxEdit) != 0) { Invalidate(); return; }   // the box: drawn by OnPaint
            using (var b = new SolidBrush(_t.Popup)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0) return;
            bool hot = (e.State & DrawItemState.Selected) != 0;
            int m = (int)(3 * _s);
            if (hot) Theme.Box(e.Graphics, Rectangle.Inflate(e.Bounds, -m, -1), 4 * _s, _t.PopupHover, _t.PopupHover);
            var text = new Rectangle(e.Bounds.X + (int)(12 * _s), e.Bounds.Y, e.Bounds.Width - (int)(12 * _s), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, Items[e.Index].ToString(), Font, text, hot ? _t.PopupHoverText : _t.Text,
                                  TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (e.Index == SelectedIndex)   // the current choice: a short bar in the accent colour, as in Windows 11
                using (var path = Theme.Round(new RectangleF(e.Bounds.X + m, e.Bounds.Y + e.Bounds.Height * 0.25f, 3 * _s, e.Bounds.Height * 0.5f), 1.5f * _s))
                using (var b = new SolidBrush(hot && _t.HighContrast ? _t.PopupHoverText : _t.Accent)) e.Graphics.FillPath(b, path);
        }
    }

    /// <summary>A plain button.</summary>
    internal sealed class PushButton : Button, IThemed
    {
        Theme _t;
        float _s = 1;
        bool _hot, _down;

        public PushButton() =>
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

        public void SetTheme(Theme t) { _t = t; BackColor = t.Card; Invalidate(); }
        public void Fit(float s) { if (_s == s && Width == (int)(116 * s)) return; _s = s; Size = new Size((int)(116 * s), (int)(32 * s)); Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_t == null) return;
            e.Graphics.Clear(BackColor);
            bool lit = _t.HighContrast && (_hot || _down);   // contrast themes have one background, so use their highlight
            Theme.Box(e.Graphics, ClientRectangle, 4 * _s, lit ? _t.Accent : _down ? _t.Card : _hot ? _t.ControlHover : _t.Control, _t.ControlBorder, Math.Max(1, (int)_s));
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, lit ? _t.AccentText : _down ? _t.SubText : _t.Text,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) _t.Focus(e.Graphics, ClientRectangle, 4 * _s, _s);
        }
    }

    /// <summary>One of the page names at the top of the window; the current one is underlined.</summary>
    internal sealed class PageTab : RadioButton, IThemed
    {
        Theme _t;
        float _s = 1;
        (float, Font) _fitted;
        bool _hot;

        public PageTab(string text)
        {
            Text = text;
            AutoSize = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        public void SetTheme(Theme t) { _t = t; BackColor = t.Back; Invalidate(); }
        public void Fit(float s) { if (_fitted == (s, Font)) return; _fitted = (s, Font); _s = s; Size = new Size(TextRenderer.MeasureText(Text, Font).Width + (int)(16 * s), (int)(38 * s)); Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_t == null) return;
            var g = e.Graphics;
            g.Clear(BackColor);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Checked || _hot ? _t.Text : _t.SubText,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Checked)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float w = 20 * _s, h = 3 * _s;
                using (var path = Theme.Round(new RectangleF((Width - w) / 2, Height - h - _s, w, h), h / 2))
                using (var b = new SolidBrush(_t.Accent)) g.FillPath(b, path);
            }
            if (Focused && ShowFocusCues) _t.Focus(g, ClientRectangle, 4 * _s, _s);
        }
    }

    /// <summary>A line of a card: a title, optional smaller text under it, and optionally a control at the right.</summary>
    internal sealed class CardRow
    {
        public Label Title, Sub;
        public Control Right;
        public Image Picture;     // at the left (About)
        public bool Strong, Large;
        public bool Line = true;  // a line above it, unless it's the first
        public bool Tight;        // close to the row above: a list of links
        public bool Hidden;       // takes no room (the rates of a display that isn't switched)
    }

    internal sealed class CardFonts : IDisposable
    {
        public readonly Font Body, Strong, Caption, Large;
        public CardFonts(FontFamily family, float s)
        {
            // Sizes in pixels, so they follow the monitor's own scaling
            Body = new Font(family, 14 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            Caption = new Font(family, 12 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            Strong = Semibold(family, 14 * s);
            Large = Semibold(family, 20 * s);
        }

        static Font Semibold(FontFamily family, float px)
        {
            if (family.Name == "Segoe UI")
            {
                var f = new Font("Segoe UI Semibold", px, FontStyle.Regular, GraphicsUnit.Pixel);
                if (f.Name == "Segoe UI Semibold") return f;
                f.Dispose();
            }
            return new Font(family, px, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        public void Dispose() { Body.Dispose(); Strong.Dispose(); Caption.Dispose(); Large.Dispose(); }
    }

    /// <summary>A rounded box holding rows.</summary>
    internal sealed class Card : Panel
    {
        public readonly List<CardRow> Rows = new List<CardRow>();
        readonly List<int> _lines = new List<int>();
        Theme _t;
        float _s = 1;

        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public CardRow Add(CardRow r)
        {
            Rows.Add(r);
            foreach (var c in new[] { r.Title, r.Sub, r.Right }) if (c != null) Controls.Add(c);
            // Clicking the text flips the switch, as with an ordinary tick box
            if (r.Right is Switch sw)
                foreach (var l in new[] { r.Title, r.Sub })
                    if (l != null) l.Click += (s, e) => { if (sw.Enabled) sw.Checked = !sw.Checked; };
            return r;
        }

        public void SetTheme(Theme t)
        {
            _t = t;
            BackColor = t.Card;
            foreach (var r in Rows)
            {
                Paint(r.Title, t.Text);
                Paint(r.Sub, t.SubText);
                (r.Right as IThemed)?.SetTheme(t);
            }
            Invalidate();

            void Paint(Label l, Color c)
            {
                if (l == null) return;
                l.BackColor = t.Card;
                l.ForeColor = c;
                if (l is LinkLabel k) { k.LinkColor = k.VisitedLinkColor = t.Link; k.ActiveLinkColor = t.Text; }
            }
        }

        /// <summary>Places the rows for this width and sets the height.</summary>
        public void Arrange(int width, float s, CardFonts fonts)
        {
            int S(float v) => (int)Math.Round(v * s);
            int pad = S(16), y = 0;
            var before = _lines.ToList();
            bool rescaled = _s != s;
            _s = s;
            _lines.Clear();
            foreach (var r in Rows)
            {
                foreach (var c in new[] { r.Title, r.Sub, r.Right }) if (c != null) c.Visible = !r.Hidden;   // (Visible reads false until the window shows)
                if (r.Hidden)
                {
                    // Still needs the current fonts: the previous ones are disposed after a change of scaling
                    if (r.Title != null) r.Title.Font = fonts.Body;
                    if (r.Sub != null) r.Sub.Font = fonts.Caption;
                    if (r.Right != null) r.Right.Font = fonts.Body;
                    continue;
                }
                if (y > 0 && r.Line && !r.Tight) _lines.Add(y);
                int left = pad + (r.Picture != null ? S(40 + 14) : 0);
                if (r.Right != null) { r.Right.Font = fonts.Body; (r.Right as IThemed)?.Fit(s); }
                int textW = Math.Max(S(60), width - left - pad - (r.Right != null ? r.Right.Width + S(12) : 0));
                int titleH = Measure(r.Title, r.Large ? fonts.Large : r.Strong ? fonts.Strong : fonts.Body);
                int subH = Measure(r.Sub, fonts.Caption);
                int textH = titleH + (subH > 0 ? S(1) + subH : 0);
                int top = r.Tight ? S(2) : S(11);
                int h = Math.Max(textH, r.Right?.Height ?? 0);
                if (r.Picture != null) h = Math.Max(h, S(40));
                if (!r.Tight) h = Math.Max(h, S(26));
                int ty = y + top + (h - textH) / 2;
                if (r.Title != null) { r.Title.Location = new Point(left, ty); ty += titleH + S(1); }
                if (r.Sub != null) r.Sub.Location = new Point(left, ty);
                if (r.Right != null) r.Right.Location = new Point(width - pad - r.Right.Width, y + top + (h - r.Right.Height) / 2);
                y += top + h + S(11);
                if (Rows.IndexOf(r) is int i && i + 1 < Rows.Count && Rows[i + 1].Tight) y -= S(9);

                int Measure(Label l, Font f)
                {
                    if (l == null) return 0;
                    l.Font = f;
                    if (l.Text.Length == 0) { l.Size = new Size(textW, 0); return 0; }
                    int need = l.GetPreferredSize(new Size(textW, 0)).Height;
                    l.Size = new Size(textW, need);
                    return need;
                }
            }
            var size = new Size(width, y);
            if (Size != size) Size = size;
            if (rescaled || !_lines.SequenceEqual(before)) Invalidate();   // a new size repaints by itself
        }

        protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Parent?.BackColor ?? BackColor);

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_t == null) return;
            Theme.Box(e.Graphics, ClientRectangle, 7 * _s, _t.Card, _t.CardBorder, Math.Max(1, (int)_s));
            using (var pen = new Pen(_t.Line))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                foreach (int y in _lines) e.Graphics.DrawLine(pen, (int)_s, y, Width - (int)_s - 1, y);
            }
            foreach (var r in Rows)
                if (r.Picture != null && r.Title != null)
                {
                    int size = (int)(40 * _s);
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(r.Picture, (int)(16 * _s), r.Title.Top + (int)(2 * _s), size, size);
                }
        }
    }

    /// <summary>One page of the window; scrolls if it's taller than the screen.</summary>
    internal sealed class Page : Panel
    {
        public readonly Panel Body = new Panel { Location = Point.Empty };
        public readonly List<Card> Cards = new List<Card>();
        public readonly Label Hint = new Label { UseMnemonic = false };   // grey text under the cards
        Theme _t;

        public Page()
        {
            AutoScroll = true;
            DoubleBuffered = true;
            Body.Controls.Add(Hint);
            Controls.Add(Body);
        }

        public void SetTheme(Theme t)
        {
            _t = t;
            BackColor = Body.BackColor = Hint.BackColor = t.Back;
            Hint.ForeColor = t.SubText;
            foreach (var c in Cards) c.SetTheme(t);
            if (IsHandleCreated) t.ApplyToScrollBars(Handle);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); _t?.ApplyToScrollBars(Handle); }

        /// <summary>Stacks the cards and sizes Body to them.</summary>
        public void Arrange(int width, float s, CardFonts fonts)
        {
            int S(float v) => (int)Math.Round(v * s);
            int side = S(16), y = S(6);
            for (int i = 0; i < Cards.Count; i++)
            {
                var c = Cards[i];
                c.TabIndex = i;
                c.Arrange(width - 2 * side, s, fonts);
                c.Location = new Point(side, y);
                y += c.Height + S(8);
            }
            if (Hint.Text.Length > 0)
            {
                Hint.Font = fonts.Caption;
                int w = width - 2 * side - S(8);
                Hint.Size = new Size(w, Hint.GetPreferredSize(new Size(w, 0)).Height);
                Hint.Location = new Point(side + S(4), y);
                y += Hint.Height + S(8);
            }
            var size = new Size(width, y + S(6));
            if (Body.Size != size) Body.Size = size;
        }
    }
}
