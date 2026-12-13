using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Shiyi
{
    internal sealed class Choice
    {
        internal readonly string Id, Label;
        internal Choice(string id, string label)
        {
            Id = id;
            Label = label;
        }
        public override string ToString() => Label;
    }
    internal static class Ui
    {
        internal static readonly Color Ink = Color.FromArgb(32, 42, 43), Muted = Color.FromArgb(86, 103, 101),
            Paper = Color.FromArgb(247, 249, 248), Binding = Color.FromArgb(237, 243, 240),
            Sheet = Color.White, ResultSheet = Color.FromArgb(233, 246, 239), ResultInk = Color.FromArgb(18, 53, 44),
            SourceBand = Color.FromArgb(244, 247, 246), ResultBand = Color.FromArgb(222, 238, 230),
            Line = Color.FromArgb(218, 226, 222), ControlLine = Color.FromArgb(164, 181, 174),
            Accent = Color.FromArgb(17, 113, 89), Selected = Color.FromArgb(204, 232, 219),
            AccentHover = Color.FromArgb(12, 94, 76), AccentPressed = Color.FromArgb(11, 77, 61),
            StopInk = Color.FromArgb(164, 54, 54), StopSurface = Color.FromArgb(254, 234, 230),
            DisabledFill = Color.FromArgb(235, 239, 237), DisabledInk = Color.FromArgb(106, 122, 117);
        internal static readonly Font Body = new Font("Microsoft YaHei UI", 10), Small = new Font("Microsoft YaHei UI", 9),
            Strong = new Font("Microsoft YaHei UI", 10, FontStyle.Bold), Editor = new Font("Microsoft YaHei", 16),
            Title = new Font("Microsoft YaHei UI", 15, FontStyle.Bold), Section = new Font("Microsoft YaHei UI", 11, FontStyle.Bold),
            Symbols = new Font("Segoe MDL2 Assets", 12);
        internal static void DrawSurface(Graphics g, Size size, Color fill, Color edge, int radius)
        {
            if (size.Width < 4 || size.Height < 4) return;
            var r = new RectangleF(0.6f, 0.6f, size.Width - 1.2f, size.Height - 1.2f);
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(edge))
            {
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }
        internal static void AddRule(Control surface, DockStyle edge)
        {
            surface.Paint += (s, e) =>
            {
                int right = surface.ClientSize.Width - 1, bottom = surface.ClientSize.Height - 1;
                using (var pen = new Pen(Line))
                {
                    if (edge == DockStyle.Right) e.Graphics.DrawLine(pen, right, 0, right, bottom);
                    else
                    {
                        int y = edge == DockStyle.Top ? 0 : bottom;
                        e.Graphics.DrawLine(pen, 0, y, right, y);
                    }
                }
            };
        }
        internal static CommandButton Button(string text, Action click, bool primary = false, string glyph = null, ButtonTone tone = ButtonTone.Normal)
        {
            var b = new CommandButton(text, glyph, primary ? ButtonTone.Primary : tone);
            b.Click += (s, e) => click();
            return b;
        }
        internal static Label Label(string text, Font font = null) => new Label
        {
            Text = text,
            Font = font ?? Body,
            ForeColor = Ink,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(2, 4, 5, 4)
        };
        internal static FlowLayoutPanel Flow(bool right = false) => new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = right ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty,
            Anchor = right ? AnchorStyles.Right : AnchorStyles.Left,
            Padding = Padding.Empty
        };
        internal static TableLayoutPanel Row() => new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
        internal static void FitWindow(Form form, Rectangle area)
        {
            if (area.Contains(form.Bounds)) return;
            int width = Math.Max(form.MinimumSize.Width, Math.Min(form.Width, area.Width));
            int height = Math.Max(form.MinimumSize.Height, Math.Min(form.Height, area.Height));
            form.SetBounds(Math.Max(area.Left, Math.Min(form.Left, area.Right - width)),
                Math.Max(area.Top, Math.Min(form.Top, area.Bottom - height)), width, height);
        }
        internal static ComboBox Combo()
        {
            var box = new ComboBox();
            ConfigureCombo(box);
            return box;
        }
        internal static void ConfigureCombo(ComboBox box)
        {
            bool language = box is LanguageBox;
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.BackColor = language ? Paper : Sheet;
            box.ForeColor = Ink;
            box.Font = Body;
            box.IntegralHeight = false;
            box.DropDownHeight = 310;
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            void SizeItems()
            {
                int padding = language ? box.DeviceDpi * 11 / 96 : Math.Max(2, box.DeviceDpi / 48);
                box.ItemHeight = (int)Math.Ceiling(box.Font.GetHeight(box.DeviceDpi)) + padding;
            }
            box.HandleCreated += (s, e) => SizeItems();
            box.DpiChangedAfterParent += (s, e) => SizeItems();
            box.DrawItem += (s, e) =>
            {
                bool selected = (e.State & (DrawItemState.Selected | DrawItemState.ComboBoxEdit)) == DrawItemState.Selected;
                Color fill = SystemInformation.HighContrast ? e.BackColor : selected ? Accent : Sheet;
                Color ink = SystemInformation.HighContrast ? e.ForeColor : !box.Enabled ? DisabledInk : selected ? Sheet : Ink;
                using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
                if (e.Index >= 0 && e.Index < box.Items.Count)
                    TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), e.Font, e.Bounds, ink,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
        }
        internal static string Id(ComboBox c) => (c.SelectedItem as Choice)?.Id;
        internal static void Pick(ComboBox c, string id)
        {
            for (int i = 0; i < c.Items.Count; i++)
                if (((Choice)c.Items[i]).Id == id)
                {
                    c.SelectedIndex = i;
                    return;
                }
            if (c.Items.Count > 0)
                c.SelectedIndex = 0;
        }
        internal static readonly Choice[] TranslationChoices ={
            new Choice("memory","MyMemory · 公共翻译"),new Choice("libre","LibreTranslate"),new Choice("json","自定义翻译 API"),
            new Choice("llm","兼容 Chat Completions 的模型"),new Choice("ollama","Ollama · 本机模型") };
    }

    // Keep Windows' language list, keyboard navigation and accessibility. Only the closed caption is custom.
    internal sealed class LanguageBox : ComboBox
    {
        private string resolved;
        internal string Resolved
        {
            get => resolved;
            set { if (value != resolved) { resolved = value; Invalidate(); } }
        }
        internal LanguageBox()
        {
            Ui.ConfigureCombo(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            MaximumSize = new Size(202, 0);
            MinimumSize = new Size(172, 0);
        }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool auto = resolved != null && (Ui.Id(this) == "auto" || Ui.Id(this) == "pair");
            string language = auto ? Languages.Name(resolved) : Text;
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            int unit = DeviceDpi / 12;
            int measured = TextRenderer.MeasureText(g, language, Ui.Section, Size.Empty, flags & ~TextFormatFlags.EndEllipsis).Width;
            int width = Math.Max(1, Math.Min(measured + 1, Width - 4 * unit));
            bool active = DroppedDown || ClientRectangle.Contains(PointToClient(MousePosition));
            var ink = SystemInformation.HighContrast ? SystemColors.WindowText : active ? Ui.Accent : ForeColor;
            g.Clear(SystemInformation.HighContrast ? SystemColors.Window : BackColor);
            TextRenderer.DrawText(g, language, Ui.Section, new Rectangle(unit, 0, width, Height), ink, flags);
            int x = width + 2 * unit, y = Height / 2;
            using (var pen = new Pen(ink, DeviceDpi / 64f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLines(pen, new[] { new Point(x, y - unit / 4), new Point(x + unit / 2, y + unit / 4), new Point(x + unit, y - unit / 4) });
            }
            if (auto && Width > x + 3 * unit)
                TextRenderer.DrawText(g, Text, Ui.Small, new Rectangle(x + 3 * unit, 0, Width - x - 3 * unit, Height),
                    SystemInformation.HighContrast ? ink : Ui.Muted, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1), ink, BackColor);
        }
    }

    internal enum ButtonTone { Normal, Primary, Quiet, Icon, Navigation }

    // Keep the native Button input, accessibility and dialog semantics; share one visual treatment.
    internal sealed class CommandButton : Button
    {
        private readonly string glyph;
        private readonly ButtonTone tone;
        private bool hover, pressed, current;
        internal bool Outlined { get; set; }
        internal bool Current
        {
            get => current;
            set { current = value; TabStop = value; Font = value ? Ui.Strong : Ui.Body; AccessibleDescription = value ? "当前分类" : null; Invalidate(); }
        }
        internal CommandButton(string text, string glyph, ButtonTone tone)
        {
            this.glyph = glyph;
            this.tone = tone;
            Text = text;
            Font = tone == ButtonTone.Primary ? Ui.Strong : tone == ButtonTone.Navigation ? Ui.Body : Ui.Small;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Anchor = AnchorStyles.Left;
            Margin = new Padding(0, 2, 6, 2);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            UseVisualStyleBackColor = false;
            TabStop = tone != ButtonTone.Navigation;
        }
        private int Px(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96.0));
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        public override Size GetPreferredSize(Size proposedSize)
        {
            if (tone == ButtonTone.Icon) return new Size(Px(36), Px(36));
            var label = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags);
            int icon = glyph == null ? 0 : Px(22);
            int padding = tone == ButtonTone.Primary ? 32 : tone == ButtonTone.Quiet ? (glyph == null ? 8 : 3) : 22;
            return new Size(label.Width + icon + Px(padding),
                Math.Max(label.Height + Px(10), Px(tone == ButtonTone.Navigation ? 40 : tone == ButtonTone.Primary ? 37 : 34)));
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } }
        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (pressed) { pressed = false; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool nav = tone == ButtonTone.Navigation;
            bool iconOnly = tone == ButtonTone.Icon;
            bool quiet = tone == ButtonTone.Quiet || iconOnly;
            bool stopping = Text == "停止朗读" || Text == "结束录音";
            Color parent = Parent?.BackColor ?? Ui.Paper;
            Color fill, ink, edge;
            if (SystemInformation.HighContrast)
            {
                fill = current || tone == ButtonTone.Primary ? SystemColors.Highlight : SystemColors.Control;
                ink = !Enabled ? SystemColors.GrayText : fill == SystemColors.Highlight ? SystemColors.HighlightText : SystemColors.ControlText;
                edge = ink;
            }
            else if (!Enabled)
            {
                fill = quiet ? Color.Transparent : Ui.DisabledFill;
                ink = Ui.DisabledInk;
                edge = Ui.Line;
            }
            else if (stopping)
            {
                fill = Ui.StopSurface;
                ink = Ui.StopInk;
                edge = hover || pressed ? ink : fill;
            }
            else if (tone == ButtonTone.Primary)
            {
                fill = pressed ? Ui.AccentPressed : hover ? Ui.AccentHover : Ui.Accent;
                ink = Ui.Sheet; edge = fill;
            }
            else
            {
                bool plain = nav || quiet;
                fill = pressed || current ? Ui.Selected : hover ? Ui.ResultBand : plain && !Outlined ? Color.Transparent : Ui.Sheet;
                ink = current || hover ? Ui.Accent : quiet ? Ui.Muted : Ui.Ink;
                edge = Outlined ? Ui.Line : plain ? fill : Ui.ControlLine;
            }
            var g = e.Graphics;
            g.Clear(parent);
            if (Width < 4 || Height < 4) return;
            if (fill.A != 0)
                Ui.DrawSurface(g, ClientSize, fill, edge, Px(tone == ButtonTone.Icon ? 18 : 8));
            if (nav && current)
                using (var marker = new SolidBrush(SystemInformation.HighContrast ? ink : Ui.Accent))
                    g.FillRectangle(marker, Px(2), Height / 4, Px(3), Height / 2);
            int labelWidth = iconOnly ? 0 : TextRenderer.MeasureText(g, Text, Font, Size.Empty, Flags).Width;
            int icon = glyph == null ? 0 : Px(22);
            int left = nav ? Px(13) : Math.Max(Px(4), (Width - labelWidth - icon) / 2);
            var draw = Flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (stopping)
            {
                int side = Px(11);
                using (var brush = new SolidBrush(ink))
                    g.FillRectangle(brush, left + (icon - side) / 2, (Height - side) / 2, side, side);
            }
            else if (glyph != null)
                TextRenderer.DrawText(g, glyph, Ui.Symbols,
                    new Rectangle(left, 0, icon, Height), ink, iconOnly ? draw | TextFormatFlags.HorizontalCenter : draw);
            if (!iconOnly)
                TextRenderer.DrawText(g, Text, Font, new Rectangle(left + icon, 0, Math.Max(1, Width - left - icon - Px(3)), Height), ink, draw);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Px(4), -Px(4)), ink, fill.A == 0 ? parent : fill);
        }
    }
}
