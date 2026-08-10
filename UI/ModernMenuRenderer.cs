using System.Drawing;
using System.Windows.Forms;

namespace RazerBatteryTaskbarCS
{
    internal class ModernMenuRenderer : ToolStripProfessionalRenderer
    {
        private bool isDark;

        public ModernMenuRenderer(bool isDark) : base(new ModernColorTable(isDark)) 
        {
            this.isDark = isDark;
            this.RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = isDark 
                ? (e.Item.Enabled ? Color.White : Color.FromArgb(120, 120, 120))
                : (e.Item.Enabled ? Color.FromArgb(30, 30, 30) : Color.FromArgb(150, 150, 150));
            
            // We draw the text manually to bypass WinForms padding calculation and align perfectly with icons.
            int textHeight = TextRenderer.MeasureText(e.Graphics, e.Text, e.TextFont).Height;
            // Shift text exactly 2 pixels down (mathematical center)
            int y = (e.Item.Height - textHeight) / 2 - 1;

            var rect = new Rectangle(e.TextRectangle.X, y, e.TextRectangle.Width, textHeight);
            
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.HidePrefix | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, rect, e.TextColor, flags);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item != null)
            {
                e.ArrowColor = isDark ? Color.White : Color.FromArgb(120, 120, 120);
                
                // Prevent the arrow from being pushed out of the menu in long texts (e.g., "Searching").
                // Anchor the arrow exactly 22 pixels inward from the right edge.
                var rect = e.ArrowRectangle;
                // Align arrow inside the hover box (to its left).
                rect.X = e.Item.Width - 22;
                rect.Y = (e.Item.Height - rect.Height) / 2; // Millimetric centering on the Y axis
                e.ArrowRectangle = rect;
            }
            base.OnRenderArrow(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                
                // Starts 6 pixels inward from the left. By subtracting 12 from width, we end exactly 6 pixels inward from the right.
                // This ensures symmetry and prevents clipping of the right rounded corners.
                var rect = new Rectangle(6, 2, e.Item.Width - 12, e.Item.Height - 4);
                
                using (var path = GetRoundedRect(rect, 4))
                using (var brush = new SolidBrush(isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0)))
                {
                    g.FillPath(brush, path);
                }
            }
            // Do not draw anything for unselected items
        }

        private System.Drawing.Drawing2D.GraphicsPath GetRoundedRect(Rectangle bounds, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var g = e.Graphics;
            using (var pen = new Pen(isDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1f))
            {
                int y = e.Item.Height / 2;
                g.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Image != null)
            {
                // Exact mathematical center: (item height - icon height) / 2
                int y = (e.Item.Height - e.Image.Height) / 2;
                // Using DrawImageUnscaled prevents the anti-aliasing (blur) engine from distorting 1:1 pixel drawings.
                e.Graphics.DrawImageUnscaled(e.Image, 0, y);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // Leave empty — Windows 11 DWM handles shadows and borders
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            // Clean and simple checkmark - no pill background, in line with Windows 11 minimal philosophy.
            // 86% white (220,220,220): softer than pure white, good contrast with background.
            int y = (e.Item.Height - 16) / 2;
            int x = e.Item.Width - 24;

            using (var pen = new Pen(isDark ? Color.FromArgb(220, 220, 220) : Color.FromArgb(50, 50, 50), 2f))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap   = System.Drawing.Drawing2D.LineCap.Round;
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                g.DrawLines(pen, new PointF[] {
                    new PointF(x + 1, y + 7),
                    new PointF(x + 5, y + 11),
                    new PointF(x + 11, y + 4)
                });
            }
        }
    }

    internal class ModernColorTable : ProfessionalColorTable
    {
        private Color bg;
        private Color hover;
        private Color sep;

        public ModernColorTable(bool isDark)
        {
            bg    = isDark ? Color.FromArgb(32, 32, 32)        : Color.FromArgb(243, 243, 243);
            hover = isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0);
            sep   = isDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0);
        }

        public override Color MenuStripGradientBegin             => bg;
        public override Color MenuStripGradientEnd               => bg;
        public override Color MenuItemSelected                   => hover;
        public override Color MenuItemBorder                     => Color.Transparent;
        public override Color MenuItemSelectedGradientBegin      => hover;
        public override Color MenuItemSelectedGradientEnd        => hover;
        public override Color MenuBorder                         => Color.Transparent;
        public override Color MenuItemPressedGradientBegin       => hover;
        public override Color MenuItemPressedGradientEnd         => hover;
        public override Color ToolStripDropDownBackground        => bg;
        public override Color ImageMarginGradientBegin           => bg;
        public override Color ImageMarginGradientMiddle          => bg;
        public override Color ImageMarginGradientEnd             => bg;
        public override Color SeparatorDark                      => sep;
        public override Color SeparatorLight                     => sep;
        public override Color ToolStripBorder                    => Color.Transparent;
    }
}
