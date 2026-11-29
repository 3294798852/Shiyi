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
        internal static readonly Color Ink = Color.FromArgb(49, 50, 39), Muted = Color.FromArgb(96, 98, 79),
            Paper = Color.FromArgb(238, 240, 221), Binding = Color.FromArgb(227, 232, 204),
            Sheet = Color.FromArgb(252, 250, 241), ResultSheet = Color.FromArgb(246, 248, 233),
            SourceBand = Color.FromArgb(242, 239, 223), ResultBand = Color.FromArgb(232, 237, 212),
            Line = Color.FromArgb(197, 199, 173), ControlLine = Color.FromArgb(133, 137, 110),
            Accent = Color.FromArgb(77, 96, 60), Selected = Color.FromArgb(211, 221, 185),
            AccentHover = Color.FromArgb(65, 83, 52), AccentPressed = Color.FromArgb(53, 68, 45),
            DisabledFill = Color.FromArgb(231, 232, 216), DisabledInk = Color.FromArgb(101, 104, 83),
            Clay = Color.FromArgb(153, 86, 56);
        internal static readonly Font Body = new Font("Microsoft YaHei UI", 10), Small = new Font("Microsoft YaHei UI", 9),
            Strong = new Font("Microsoft YaHei UI", 10, FontStyle.Bold), Editor = new Font("Microsoft YaHei UI", 12),
            Title = HeadingFont(), Section = new Font(Title.FontFamily, 13, FontStyle.Bold),
            Symbols = new Font("Segoe MDL2 Assets", 11);
        private static Font HeadingFont()
        {
            try { using (var face = new FontFamily("Noto Serif SC")) return new Font(face, 18, FontStyle.Bold); }
            catch (ArgumentException) { return new Font("SimSun", 18, FontStyle.Bold); }
        }
        internal static Bitmap CreatePaperGrain()
        {
            var tile = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(tile))
            using (var fleck = new Pen(Color.FromArgb(7, 111, 100, 68)))
            using (var light = new Pen(Color.FromArgb(25, 255, 253, 235)))
            {
                g.Clear(Binding);
                var pattern = new Random(41);
                for (int i = 0; i < 190; i++)
                {
                    int x = pattern.Next(tile.Width), y = pattern.Next(tile.Height);
                    g.DrawLine(i % 3 == 0 ? light : fleck, x, y, x + pattern.Next(1, 4), y);
                }
            }
            return tile;
        }
        internal static void PaperBand(Control band, Image grain, DockStyle edge)
        {
            band.BackColor = Binding;
            band.BackgroundImage = grain;
            band.BackgroundImageLayout = ImageLayout.Tile;
            AddRule(band, edge);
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
            var box = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Standard,
                DrawMode = DrawMode.OwnerDrawFixed, BackColor = Sheet, ForeColor = Ink, Font = Body,
                IntegralHeight = false, DropDownHeight = 310, Anchor = AnchorStyles.Left | AnchorStyles.Right
            };
            void SizeItems() => box.ItemHeight = (int)Math.Ceiling(box.Font.GetHeight(box.DeviceDpi)) + Math.Max(2, box.DeviceDpi / 48);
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
            return box;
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

    internal enum ButtonTone { Normal, Primary, Quiet, Navigation }

    // Keep the native Button input, accessibility and dialog semantics; share one visual treatment.
    internal sealed class CommandButton : Button
    {
        private readonly string glyph;
        private readonly ButtonTone tone;
        private bool hover, pressed, current;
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
            var label = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags);
            int icon = glyph == null ? 0 : Px(22);
            return new Size(label.Width + icon + Px(tone == ButtonTone.Primary ? 34 : 22),
                Math.Max(label.Height + Px(10), Px(tone == ButtonTone.Navigation ? 40 : 33)));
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
            Color parent = Parent?.BackColor ?? Ui.Paper;
            Color fill, ink, edge;
            if (SystemInformation.HighContrast)
            {
                fill = current || tone == ButtonTone.Primary ? SystemColors.Highlight : SystemColors.Control;
                ink = !Enabled ? SystemColors.GrayText : fill == SystemColors.Highlight ? SystemColors.HighlightText : SystemColors.ControlText;
                edge = ink;
            }
            else if (!Enabled) { fill = Ui.DisabledFill; ink = Ui.DisabledInk; edge = Ui.Line; }
            else if (tone == ButtonTone.Primary)
            {
                fill = pressed ? Ui.AccentPressed : hover ? Ui.AccentHover : Ui.Accent;
                ink = Ui.Sheet; edge = fill;
            }
            else
            {
                bool plain = nav || tone == ButtonTone.Quiet;
                fill = pressed || current ? Ui.Selected : hover ? Ui.ResultBand : plain ? Color.Transparent : Ui.Sheet;
                ink = current || tone == ButtonTone.Quiet ? Ui.Accent : Ui.Ink;
                edge = plain ? fill : Ui.ControlLine;
            }
            var g = e.Graphics;
            g.Clear(parent);
            if (nav && Parent?.BackgroundImage is Image paper && !SystemInformation.HighContrast)
            {
                using (var brush = new TextureBrush(paper))
                {
                    brush.TranslateTransform(-Left, -Top);
                    g.FillRectangle(brush, ClientRectangle);
                }
            }
            if (Width < 4 || Height < 4) return;
            if (fill.A != 0)
            {
                var r = new RectangleF(0.6f, 0.6f, Width - 1.2f, Height - 1.2f);
                float d = Math.Min(Px(12), Math.Min(r.Width, r.Height));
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
            if (nav && current)
                using (var marker = new SolidBrush(SystemInformation.HighContrast ? ink : Ui.Accent))
                    g.FillRectangle(marker, Px(2), Height / 4, Px(3), Height / 2);
            int labelWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty, Flags).Width;
            int icon = glyph == null ? 0 : Px(22);
            int left = nav ? Px(13) : Math.Max(Px(4), (Width - labelWidth - icon) / 2);
            var draw = Flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (glyph != null)
                TextRenderer.DrawText(g, Text == "停止朗读" || Text == "结束录音" ? "\uE71A" : glyph, Ui.Symbols,
                    new Rectangle(left, 0, icon, Height), ink, draw);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left + icon, 0, Math.Max(1, Width - left - icon - Px(3)), Height), ink, draw);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Px(4), -Px(4)), ink, fill.A == 0 ? parent : fill);
        }
    }
}
