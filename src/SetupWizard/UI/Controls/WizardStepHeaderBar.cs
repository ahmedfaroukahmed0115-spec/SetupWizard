using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SetupWizard.UI.Controls
{
    public enum WizardStepIconKind
    {
        Maintenance,
        SystemScan,
        PreFlight,
        Prerequisites,
        Drive,
        Database,
        IisSsl,
        Review,
        Installing,
        Complete
    }

    public class WizardStepDescriptor
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public WizardStepIconKind Icon { get; set; }
    }

    /// <summary>
    /// Frameless branded Sirar header bar combining:
    /// - 3px Sirar purple-to-coral top accent strip
    /// - Sirar logo + product version subtitle
    /// - Interactive draggable window chrome + custom Minimize &amp; Close buttons
    /// - Modern pill-card horizontal step progress icons
    /// </summary>
    public class WizardStepHeaderBar : Control
    {
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HT_CAPTION = 0x2;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private readonly List<WizardStepDescriptor> _steps = new List<WizardStepDescriptor>();
        private int _activeIndex;
        private Image _brandLogo;
        private string _productTitle = string.Empty;
        private string _productVersion = string.Empty;

        private Rectangle _btnMinRect;
        private Rectangle _btnCloseRect;
        private bool _hoverMin;
        private bool _hoverClose;

        public event EventHandler MinimizeRequested;
        public event EventHandler CloseRequested;

        public WizardStepHeaderBar()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);

            Height = 112;
            Dock = DockStyle.Top;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        }

        public void SetBranding(Image logo, string productTitle, string productVersion)
        {
            _brandLogo = logo != null ? TrimTransparentMargins(logo) : null;
            _productTitle = productTitle ?? string.Empty;
            _productVersion = productVersion ?? string.Empty;
            Invalidate();
        }

        private static Image TrimTransparentMargins(Image source)
        {
            try
            {
                using (var bmp = new Bitmap(source))
                {
                    int minX = bmp.Width, minY = bmp.Height, maxX = -1, maxY = -1;
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.A > 15 && !(c.R > 248 && c.G > 248 && c.B > 248 && c.A == 255))
                            {
                                if (x < minX) minX = x;
                                if (y < minY) minY = y;
                                if (x > maxX) maxX = x;
                                if (y > maxY) maxY = y;
                            }
                        }
                    }

                    if (maxX < minX || maxY < minY)
                        return source;

                    int pad = 4;
                    minX = Math.Max(0, minX - pad);
                    minY = Math.Max(0, minY - pad);
                    maxX = Math.Min(bmp.Width - 1, maxX + pad);
                    maxY = Math.Min(bmp.Height - 1, maxY + pad);

                    var rect = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
                    return bmp.Clone(rect, bmp.PixelFormat);
                }
            }
            catch
            {
                return source;
            }
        }

        public void SetSteps(IEnumerable<WizardStepDescriptor> steps)
        {
            _steps.Clear();
            if (steps != null)
            {
                _steps.AddRange(steps);
            }
            _activeIndex = 0;
            Invalidate();
        }

        public void SetActiveStep(string key)
        {
            int idx = _steps.FindIndex(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _activeIndex = idx;
                Invalidate();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateButtonBounds();
        }

        private void UpdateButtonBounds()
        {
            int btnW = 36;
            int btnH = 28;
            int topY = 4;
            _btnCloseRect = new Rectangle(Width - btnW - 4, topY, btnW, btnH);
            _btnMinRect = new Rectangle(Width - btnW * 2 - 6, topY, btnW, btnH);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hMin = _btnMinRect.Contains(e.Location);
            bool hClose = _btnCloseRect.Contains(e.Location);
            if (hMin != _hoverMin || hClose != _hoverClose)
            {
                _hoverMin = hMin;
                _hoverClose = hClose;
                Cursor = (hMin || hClose) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverMin || _hoverClose)
            {
                _hoverMin = false;
                _hoverClose = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            if (_btnCloseRect.Contains(e.Location))
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (_btnMinRect.Contains(e.Location))
            {
                MinimizeRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            // Allow dragging the frameless form from anywhere on the header
            var form = FindForm();
            if (form != null)
            {
                ReleaseCapture();
                SendMessage(form.Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            UpdateButtonBounds();

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // 1. Clean light-lavender header surface gradient
            using (var bgBrush = new LinearGradientBrush(
                ClientRectangle,
                Color.FromArgb(255, 255, 255),
                Color.FromArgb(245, 243, 255),
                LinearGradientMode.Vertical))
            {
                g.FillRectangle(bgBrush, ClientRectangle);
            }

            // 2. Top 3px Sirar brand gradient bar (Deep Purple -> Vibrant Purple -> Coral)
            var topBarRect = new Rectangle(0, 0, Width, 3);
            using (var accentBrush = new LinearGradientBrush(
                topBarRect,
                Color.FromArgb(79, 0, 140),
                Color.FromArgb(255, 55, 94),
                LinearGradientMode.Horizontal))
            {
                g.FillRectangle(accentBrush, topBarRect);
            }

            // Bottom subtle divider
            using (var borderPen = new Pen(Color.FromArgb(221, 214, 254), 1f))
            {
                g.DrawLine(borderPen, 0, Height - 1, Width, Height - 1);
            }

            // 3. Draw custom Minimize & Close buttons (top-right)
            DrawWindowButton(g, _btnMinRect, isClose: false, hovered: _hoverMin);
            DrawWindowButton(g, _btnCloseRect, isClose: true, hovered: _hoverClose);

            // 4. Draw Sirar brand logo centered in the left brand area
            int leftStart = 40;
            if (_brandLogo != null)
            {
                float brandZoneWidth = 174f;
                float maxH = 62f;
                float maxW = 140f;
                float scale = Math.Min(maxW / _brandLogo.Width, maxH / _brandLogo.Height);
                float drawW = _brandLogo.Width * scale;
                float drawH = _brandLogo.Height * scale;
                float logoX = (brandZoneWidth - drawW) / 2f;
                float logoY = 3f + ((Height - 4f) - drawH) / 2f;

                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_brandLogo, logoX, logoY, drawW, drawH);

                float sepX = brandZoneWidth;
                using (var sepPen = new Pen(Color.FromArgb(216, 180, 254), 1.2f))
                {
                    g.DrawLine(sepPen, sepX, 16f, sepX, Height - 16f);
                }

                leftStart = (int)Math.Ceiling(sepX + 38f);
            }

            if (_steps.Count == 0)
                return;

            int count = _steps.Count;
            int rightPad = 92; // clear room for Minimize / Close buttons
            float usableWidth = Math.Max(140, Width - leftStart - rightPad);
            float stepGap = count > 1 ? usableWidth / (count - 1) : 0;
            float centerY = 44f;
            float radius = 21f;

            // 5. Draw connecting tracks between step circles
            for (int i = 0; i < count - 1; i++)
            {
                float x1 = leftStart + i * stepGap + radius + 4;
                float x2 = leftStart + (i + 1) * stepGap - radius - 4;
                if (x2 <= x1) continue;

                bool completed = i < _activeIndex;
                if (completed)
                {
                    using (var trackPen = new Pen(Color.FromArgb(22, 163, 74), 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(trackPen, x1, centerY, x2, centerY);
                    }
                }
                else
                {
                    using (var trackPen = new Pen(Color.FromArgb(203, 213, 225), 2f) { DashStyle = DashStyle.Dot })
                    {
                        g.DrawLine(trackPen, x1, centerY, x2, centerY);
                    }
                }
            }

            // 6. Draw each step pill, badge, icon, and title
            for (int i = 0; i < count; i++)
            {
                float cx = count > 1 ? leftStart + i * stepGap : (leftStart + Width - rightPad) / 2f;
                bool isCompleted = i < _activeIndex;
                bool isActive = i == _activeIndex;

                float pillWidth = Math.Min(92f, Math.Max(64f, stepGap - 4f));
                var pillRect = new RectangleF(cx - pillWidth / 2f, 13f, pillWidth, Height - 22f);

                if (isActive)
                {
                    using (var path = CreateRoundedRectPath(pillRect, 10f))
                    using (var fill = new LinearGradientBrush(pillRect, Color.FromArgb(255, 255, 255), Color.FromArgb(237, 233, 254), LinearGradientMode.Vertical))
                    using (var pen = new Pen(Color.FromArgb(139, 92, 246), 1.3f))
                    {
                        g.FillPath(fill, path);
                        g.DrawPath(pen, path);
                    }
                }

                var badgeRect = new RectangleF(cx - radius, centerY - radius, radius * 2, radius * 2);

                if (isCompleted)
                {
                    using (var grad = new LinearGradientBrush(badgeRect, Color.FromArgb(34, 197, 94), Color.FromArgb(21, 128, 61), LinearGradientMode.ForwardDiagonal))
                    {
                        g.FillEllipse(grad, badgeRect);
                    }
                    DrawCheckmark(g, cx, centerY, Color.White);
                }
                else if (isActive)
                {
                    using (var haloBrush = new SolidBrush(Color.FromArgb(38, 124, 58, 237)))
                    {
                        g.FillEllipse(haloBrush, cx - radius - 3.5f, centerY - radius - 3.5f, (radius + 3.5f) * 2, (radius + 3.5f) * 2);
                    }
                    using (var grad = new LinearGradientBrush(badgeRect, Color.FromArgb(124, 58, 237), Color.FromArgb(79, 0, 140), LinearGradientMode.ForwardDiagonal))
                    {
                        g.FillEllipse(grad, badgeRect);
                    }
                    DrawStepIcon(g, _steps[i].Icon, cx, centerY, Color.White);
                }
                else
                {
                    using (var bg = new SolidBrush(Color.White))
                    using (var ring = new Pen(Color.FromArgb(203, 213, 225), 1.5f))
                    {
                        g.FillEllipse(bg, badgeRect);
                        g.DrawEllipse(ring, badgeRect);
                    }
                    DrawStepIcon(g, _steps[i].Icon, cx, centerY, Color.FromArgb(100, 116, 139));
                }

                Color textColor = isActive
                    ? Color.FromArgb(79, 0, 140)
                    : isCompleted
                        ? Color.FromArgb(21, 128, 61)
                        : Color.FromArgb(100, 116, 139);

                using (var font = new Font("Segoe UI", 8.5f, isActive ? FontStyle.Bold : FontStyle.Regular))
                using (var textBrush = new SolidBrush(textColor))
                using (var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Near,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap
                })
                {
                    var labelRect = new RectangleF(cx - pillWidth / 2f + 1f, centerY + radius + 6f, pillWidth - 2f, 20f);
                    g.DrawString(_steps[i].Title, font, textBrush, labelRect, sf);
                }
            }
        }

        private static void DrawWindowButton(Graphics g, Rectangle rect, bool isClose, bool hovered)
        {
            if (hovered)
            {
                Color bg = isClose ? Color.FromArgb(255, 55, 94) : Color.FromArgb(237, 233, 254);
                using (var path = CreateRoundedRectPath(rect, 6f))
                using (var brush = new SolidBrush(bg))
                {
                    g.FillPath(brush, path);
                }
            }

            Color glyphColor = (hovered && isClose)
                ? Color.White
                : Color.FromArgb(71, 85, 105);

            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;

            using (var pen = new Pen(glyphColor, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (isClose)
                {
                    g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                    g.DrawLine(pen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                }
                else
                {
                    g.DrawLine(pen, cx - 5f, cy + 1f, cx + 5f, cy + 1f);
                }
            }
        }

        private static GraphicsPath CreateRoundedRectPath(RectangleF rect, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void DrawCheckmark(Graphics g, float cx, float cy, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(1.35f, 1.35f);
            using (var pen = new Pen(color, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(-5.5f, 0.5f),
                    new PointF(-1.5f, 4.5f),
                    new PointF(6.0f, -4.0f)
                });
            }
            g.Restore(state);
        }

        private static void DrawStepIcon(Graphics g, WizardStepIconKind kind, float cx, float cy, Color color)
        {
            if (kind == WizardStepIconKind.Complete)
            {
                DrawCheckmark(g, cx, cy, color);
                return;
            }

            var state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(1.35f, 1.35f);
            cx = 0f;
            cy = 0f;
            using (var pen = new Pen(color, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            {
                switch (kind)
                {
                    case WizardStepIconKind.Maintenance:
                        g.DrawEllipse(pen, cx - 5.5f, cy - 5.5f, 11f, 11f);
                        g.FillEllipse(brush, cx - 2.3f, cy - 2.3f, 4.6f, 4.6f);
                        break;

                    case WizardStepIconKind.SystemScan:
                        g.DrawEllipse(pen, cx - 6f, cy - 6f, 9f, 9f);
                        g.DrawLine(pen, cx + 1.8f, cy + 1.8f, cx + 6.5f, cy + 6.5f);
                        break;

                    case WizardStepIconKind.PreFlight:
                        g.DrawPolygon(pen, new[]
                        {
                            new PointF(cx, cy - 7.2f),
                            new PointF(cx + 6.2f, cy - 4.5f),
                            new PointF(cx + 5.2f, cy + 1.8f),
                            new PointF(cx, cy + 7.2f),
                            new PointF(cx - 5.2f, cy + 1.8f),
                            new PointF(cx - 6.2f, cy - 4.5f)
                        });
                        break;

                    case WizardStepIconKind.Prerequisites:
                        g.DrawRectangle(pen, cx - 6f, cy - 5f, 12f, 10f);
                        g.DrawLine(pen, cx - 6f, cy - 1f, cx + 6f, cy - 1f);
                        g.DrawLine(pen, cx, cy - 5f, cx, cy + 5f);
                        break;

                    case WizardStepIconKind.Drive:
                        g.DrawRectangle(pen, cx - 7f, cy - 4.5f, 14f, 9f);
                        g.DrawLine(pen, cx - 7f, cy + 1f, cx + 7f, cy + 1f);
                        g.FillEllipse(brush, cx + 3f, cy + 2f, 2.2f, 2.2f);
                        break;

                    case WizardStepIconKind.Database:
                        g.DrawEllipse(pen, cx - 6f, cy - 6.5f, 12f, 4f);
                        g.DrawLine(pen, cx - 6f, cy - 4.5f, cx - 6f, cy + 4.5f);
                        g.DrawLine(pen, cx + 6f, cy - 4.5f, cx + 6f, cy + 4.5f);
                        g.DrawArc(pen, cx - 6f, cy + 2.5f, 12f, 4f, 0, 180);
                        g.DrawArc(pen, cx - 6f, cy - 1.5f, 12f, 4f, 0, 180);
                        break;

                    case WizardStepIconKind.IisSsl:
                        g.DrawArc(pen, cx - 3.5f, cy - 7.5f, 7f, 7f, 180, 180);
                        g.DrawRectangle(pen, cx - 5.5f, cy - 1f, 11f, 7.5f);
                        g.FillEllipse(brush, cx - 1.2f, cy + 1.5f, 2.4f, 2.4f);
                        break;

                    case WizardStepIconKind.Review:
                        g.DrawRectangle(pen, cx - 5.5f, cy - 6.5f, 11f, 13f);
                        g.DrawLine(pen, cx - 2.5f, cy - 6.5f, cx + 2.5f, cy - 6.5f);
                        g.DrawLine(pen, cx - 3f, cy - 2f, cx + 3f, cy - 2f);
                        g.DrawLine(pen, cx - 3f, cy + 1f, cx + 3f, cy + 1f);
                        g.DrawLine(pen, cx - 3f, cy + 4f, cx + 1.5f, cy + 4f);
                        break;

                    case WizardStepIconKind.Installing:
                        g.FillPolygon(brush, new[]
                        {
                            new PointF(cx - 3.5f, cy - 5.5f),
                            new PointF(cx + 6f, cy),
                            new PointF(cx - 3.5f, cy + 5.5f)
                        });
                        break;
                }
            }
            g.Restore(state);
        }
    }
}
