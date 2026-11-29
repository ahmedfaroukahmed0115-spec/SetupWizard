using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SetupWizard.UI.Controls
{
    /// <summary>
    /// Smoothly anti-aliased rounded button matching the 10px corner radius of WizardStepHeaderBar.
    /// </summary>
    public class RoundedActionButton : Control
    {
        private bool _isHovered;
        private bool _isPressed;

        public bool IsPrimary { get; set; }
        public float CornerRadius { get; set; } = 10f;

        public RoundedActionButton()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);

            Height = 36;
            Width = 118;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                _isPressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_isPressed)
            {
                _isPressed = false;
                Invalidate();
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
            using (var path = CreateRoundedRectPath(rect, CornerRadius))
            {
                Color fillTop;
                Color fillBottom;
                Color borderColor;
                Color textColor;

                if (!Enabled)
                {
                    fillTop = Color.FromArgb(241, 245, 249);
                    fillBottom = Color.FromArgb(226, 232, 240);
                    borderColor = Color.FromArgb(203, 213, 225);
                    textColor = Color.FromArgb(148, 163, 184);
                }
                else if (IsPrimary)
                {
                    if (_isPressed)
                    {
                        fillTop = Color.FromArgb(64, 0, 115);
                        fillBottom = Color.FromArgb(79, 0, 140);
                    }
                    else if (_isHovered)
                    {
                        fillTop = Color.FromArgb(124, 58, 237);
                        fillBottom = Color.FromArgb(91, 33, 182);
                    }
                    else
                    {
                        fillTop = Color.FromArgb(109, 40, 217);
                        fillBottom = Color.FromArgb(79, 0, 140);
                    }
                    borderColor = Color.FromArgb(79, 0, 140);
                    textColor = Color.White;
                }
                else
                {
                    if (_isPressed)
                    {
                        fillTop = Color.FromArgb(237, 233, 254);
                        fillBottom = Color.FromArgb(221, 214, 254);
                        borderColor = Color.FromArgb(124, 58, 237);
                        textColor = Color.FromArgb(79, 0, 140);
                    }
                    else if (_isHovered)
                    {
                        fillTop = Color.FromArgb(250, 245, 255);
                        fillBottom = Color.FromArgb(237, 233, 254);
                        borderColor = Color.FromArgb(139, 92, 246);
                        textColor = Color.FromArgb(79, 0, 140);
                    }
                    else
                    {
                        fillTop = Color.White;
                        fillBottom = Color.FromArgb(248, 250, 252);
                        borderColor = Color.FromArgb(196, 181, 253);
                        textColor = Color.FromArgb(51, 65, 85);
                    }
                }

                using (var fill = new LinearGradientBrush(rect, fillTop, fillBottom, LinearGradientMode.Vertical))
                using (var pen = new Pen(borderColor, 1.3f))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }

                using (var brush = new SolidBrush(textColor))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(Text, Font, brush, rect, sf);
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
    }
}
