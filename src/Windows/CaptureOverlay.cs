using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shiyi
{
    internal sealed class CaptureOverlay : Form
    {
        [DllImport("dwmapi")] private static extern int DwmFlush();
        [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int bytes);
        private const int DisableTransitions = 3; // DWMWA_TRANSITIONS_FORCEDISABLED
        private readonly Bitmap desktop;
        private Point anchor;
        private Rectangle region;
        private bool dragging;
        private CaptureOverlay(Bitmap desktop, Rectangle bounds, Action<IntPtr> presented)
        {
            this.desktop = desktop;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            Text = "拾译 · 框选屏幕";
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; } anchor = e.Location; dragging = true; Capture = true; };
            MouseMove += (s, e) => { if (dragging) { UpdateRegion(e.Location); Invalidate(); } };
            MouseUp += (s, e) => { if (!dragging) return; UpdateRegion(e.Location); Capture = false; dragging = false; DialogResult = region.Width >= 2 && region.Height >= 2 ? DialogResult.OK : DialogResult.Cancel; };
            Shown += (s, e) =>
            {
                Bounds = bounds;
                Desktop.PresentWindow(Handle, true);
                presented(Handle);
            };
        }
        private void UpdateRegion(Point end)
        {
            region = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(Math.Min(anchor.X, end.X), Math.Min(anchor.Y, end.Y), Math.Max(anchor.X, end.X), Math.Max(anchor.Y, end.Y)));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImageUnscaled(desktop, Point.Empty);
            using (var shade = new SolidBrush(Color.FromArgb(98, 14, 26, 30)))
            {
                if (!region.IsEmpty)
                    e.Graphics.ExcludeClip(region);
                e.Graphics.FillRectangle(shade, ClientRectangle);
                e.Graphics.ResetClip();
            }
            if (!region.IsEmpty)
                using (var pen = new Pen(Color.Turquoise, 2))
                    e.Graphics.DrawRectangle(pen, region);
        }
        private static void HideForCapture(Form owner)
        {
            if (!owner.Visible) return;
            // DwmFlush waits for a present, not the end of a multi-frame fade.
            IntPtr handle = owner.Handle;
            int disabled = 1;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(handle, DisableTransitions, ref disabled, sizeof(int)));
            try
            {
                owner.Hide();
                Marshal.ThrowExceptionForHR(DwmFlush());
            }
            finally
            {
                disabled = 0;
                DwmSetWindowAttribute(handle, DisableTransitions, ref disabled, sizeof(int));
            }
        }
        internal static void CopyScreen(Graphics target, Rectangle bounds) =>
            target.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        internal static Bitmap Pick(Form owner, Action<Graphics, Rectangle> copyScreen, Action<IntPtr> presented)
        {
            HideForCapture(owner);
            var bounds = SystemInformation.VirtualScreen;
            using (var screen = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(screen))
                    copyScreen(g, bounds);
                using (var overlay = new CaptureOverlay(screen, bounds, presented))
                    return overlay.ShowDialog(owner) == DialogResult.OK ? screen.Clone(overlay.region, PixelFormat.Format32bppRgb) : null;
            }
        }
    }
}
