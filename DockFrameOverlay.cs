using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace TaskbarDock {
    /// <summary>
    /// Click-through per-pixel-alpha vector overlay that draws smooth anti-aliased
    /// rounded corners and subtle glass border over the clipped taskbar dock capsule(s).
    /// </summary>
    public class DockFrameOverlay : Form {
        private int _lastX = int.MinValue;
        private int _lastY = int.MinValue;
        private int _lastW = -1;
        private int _lastH = -1;
        private Rectangle _lastAppsRect = Rectangle.Empty;
        private Rectangle _lastTrayRect = Rectangle.Empty;
        private int _lastRadius = -1;
        private int _lastOpacity = -1;

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED |
                              NativeMethods.WS_EX_TRANSPARENT |
                              NativeMethods.WS_EX_TOOLWINDOW |
                              NativeMethods.WS_EX_TOPMOST |
                              NativeMethods.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation {
            get { return true; }
        }

        public DockFrameOverlay() {
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            this.TopMost = true;
            this.StartPosition = FormStartPosition.Manual;
            this.Size = new Size(1, 1);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == NativeMethods.WM_NCHITTEST) {
                m.Result = (IntPtr)NativeMethods.HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }

        public void EnsureTopMost() {
            if (!this.Visible) return;
            NativeMethods.SetWindowPos(
                this.Handle,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        public void UpdateFrame(Rectangle appsScreenRect, Rectangle trayScreenRect, int cornerRadius, int opacity, bool visible) {
            if (!visible || opacity <= 0 || (appsScreenRect.IsEmpty && trayScreenRect.IsEmpty)) {
                if (this.Visible) this.Hide();
                return;
            }

            Rectangle bounds = Rectangle.Empty;
            if (!appsScreenRect.IsEmpty && !trayScreenRect.IsEmpty) {
                bounds = Rectangle.Union(appsScreenRect, trayScreenRect);
            } else if (!appsScreenRect.IsEmpty) {
                bounds = appsScreenRect;
            } else {
                bounds = trayScreenRect;
            }

            if (bounds.Width <= 2 || bounds.Height <= 2) {
                if (this.Visible) this.Hide();
                return;
            }

            bool changed = !this.Visible ||
                           _lastX != bounds.X ||
                           _lastY != bounds.Y ||
                           _lastW != bounds.Width ||
                           _lastH != bounds.Height ||
                           _lastAppsRect != appsScreenRect ||
                           _lastTrayRect != trayScreenRect ||
                           _lastRadius != cornerRadius ||
                           _lastOpacity != opacity;

            if (!changed) return;

            _lastX = bounds.X;
            _lastY = bounds.Y;
            _lastW = bounds.Width;
            _lastH = bounds.Height;
            _lastAppsRect = appsScreenRect;
            _lastTrayRect = trayScreenRect;
            _lastRadius = cornerRadius;
            _lastOpacity = opacity;

            if (!this.Visible) {
                this.Show();
            }

            RenderLayeredBitmap(bounds, appsScreenRect, trayScreenRect, cornerRadius, opacity);
            EnsureTopMost();
        }

        private void RenderLayeredBitmap(Rectangle bounds, Rectangle appsScreenRect, Rectangle trayScreenRect, int cornerRadius, int opacity) {
            int w = bounds.Width;
            int h = bounds.Height;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb)) {
                using (Graphics g = Graphics.FromImage(bmp)) {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;

                    if (!appsScreenRect.IsEmpty) {
                        Rectangle localApps = new Rectangle(
                            appsScreenRect.X - bounds.X,
                            appsScreenRect.Y - bounds.Y,
                            appsScreenRect.Width,
                            appsScreenRect.Height);
                        DrawCapsuleEdge(g, localApps, cornerRadius, opacity);
                    }

                    if (!trayScreenRect.IsEmpty) {
                        Rectangle localTray = new Rectangle(
                            trayScreenRect.X - bounds.X,
                            trayScreenRect.Y - bounds.Y,
                            trayScreenRect.Width,
                            trayScreenRect.Height);
                        DrawCapsuleEdge(g, localTray, cornerRadius, opacity);
                    }
                }

                IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr oldBitmap = IntPtr.Zero;

                try {
                    hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                    oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

                    NativeMethods.SIZE size = new NativeMethods.SIZE(w, h);
                    NativeMethods.POINT ptSrc = new NativeMethods.POINT(0, 0);
                    NativeMethods.POINT ptDst = new NativeMethods.POINT(bounds.X, bounds.Y);
                    NativeMethods.BLENDFUNCTION blend = new NativeMethods.BLENDFUNCTION {
                        BlendOp = NativeMethods.AC_SRC_OVER,
                        BlendFlags = 0,
                        SourceConstantAlpha = 255,
                        AlphaFormat = NativeMethods.AC_SRC_ALPHA
                    };

                    NativeMethods.UpdateLayeredWindow(
                        this.Handle,
                        screenDc,
                        ref ptDst,
                        ref size,
                        memDc,
                        ref ptSrc,
                        0,
                        ref blend,
                        NativeMethods.ULW_ALPHA);
                } finally {
                    if (oldBitmap != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBitmap);
                    if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
                    NativeMethods.DeleteDC(memDc);
                    NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private static void DrawCapsuleEdge(Graphics g, Rectangle rect, int cornerRadius, int opacity) {
            if (rect.Width <= 4 || rect.Height <= 4) return;

            float maxR = Math.Min(rect.Width, rect.Height) / 2.0f;
            float r = Math.Max(0.0f, Math.Min(maxR, cornerRadius));
            int ringAlpha = Math.Max(0, Math.Min(255, opacity));

            // 4.5px anti-aliased ring overlaps the 1px-inset GDI SetWindowRgn boundary
            // so GDI's integer-rounded corner staircase never leaves transparent holes.
            const float ringThickness = 4.5f;

            using (GraphicsPath ringPath = new GraphicsPath(FillMode.Alternate)) {
                AddRoundedRect(ringPath, rect.X, rect.Y, rect.Width, rect.Height, r);
                float innerW = rect.Width - ringThickness * 2.0f;
                float innerH = rect.Height - ringThickness * 2.0f;
                if (innerW > 2.0f && innerH > 2.0f) {
                    float innerR = Math.Max(0.0f, r - ringThickness);
                    AddRoundedRect(ringPath, rect.X + ringThickness, rect.Y + ringThickness, innerW, innerH, innerR);
                }
                using (SolidBrush fillBrush = new SolidBrush(Color.FromArgb(ringAlpha, 24, 24, 26))) {
                    g.FillPath(fillBrush, ringPath);
                }
            }

            // Crisp 1px subtle glass highlight border around the outer vector edge
            using (GraphicsPath borderPath = new GraphicsPath()) {
                float inset = 0.5f;
                float bw = rect.Width - 1.0f;
                float bh = rect.Height - 1.0f;
                float br = Math.Max(0.0f, r - inset);
                AddRoundedRect(borderPath, rect.X + inset, rect.Y + inset, bw, bh, br);
                using (Pen borderPen = new Pen(Color.FromArgb(44, 255, 255, 255), 1.0f)) {
                    g.DrawPath(borderPen, borderPath);
                }
            }
        }

        private static void AddRoundedRect(GraphicsPath path, float x, float y, float w, float h, float r) {
            if (r <= 0.5f) {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return;
            }
            float d = r * 2.0f;
            if (d > w) d = w;
            if (d > h) d = h;
            path.StartFigure();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
        }
    }
}
