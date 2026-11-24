using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace SmallWebBrowser
{
    internal sealed class ChromeBand : TableLayoutPanel
    {
        internal const int RowHeight = 22;
        internal const int IconSize = 16;
        internal const int DividerSize = 2;
        internal const int ButtonWidth = 24;

        internal ChromeBand()
        {
            BackColor = SystemColors.Control;
            Height = RowHeight;
            Margin = Padding.Empty;
            Padding = new Padding(0, 0, 0, DividerSize);
            RowCount = 1;
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            DrawDivider(e.Graphics, 0, Height - DividerSize, Width, true);
        }

        internal static void DrawDivider(Graphics graphics, int x, int y, int length, bool horizontal)
        {
            graphics.FillRectangle(SystemBrushes.ControlDark, x, y, horizontal ? length : 1, horizontal ? 1 : length);
            graphics.FillRectangle(SystemBrushes.ControlLightLight, horizontal ? x : x + 1, horizontal ? y + 1 : y,
                horizontal ? length : 1, horizontal ? 1 : length);
        }

        internal static void DrawHotButton(Graphics graphics, Rectangle bounds, bool pressed)
        {
            var state = pressed ? VisualStyleElement.ToolBar.Button.Pressed : VisualStyleElement.ToolBar.Button.Hot;
            if (!SystemInformation.HighContrast && VisualStyleRenderer.IsSupported && VisualStyleRenderer.IsElementDefined(state))
                new VisualStyleRenderer(state).DrawBackground(graphics, bounds);
            else if (SystemInformation.HighContrast)
                ControlPaint.DrawBorder(graphics, bounds, SystemColors.WindowText, ButtonBorderStyle.Solid);
            else
                ControlPaint.DrawBorder3D(graphics, bounds, pressed ? Border3DStyle.Sunken : Border3DStyle.Raised);
        }

        internal static void DrawIcon(Graphics graphics, Image icon, Rectangle bounds, Color face, bool enabled)
        {
            int x = bounds.Left + (bounds.Width - IconSize) / 2;
            int y = bounds.Top + (bounds.Height - IconSize) / 2;
            if (enabled) graphics.DrawImageUnscaled(icon, x, y);
            else ControlPaint.DrawImageDisabled(graphics, icon, x, y, face);
        }
    }

    internal sealed class ChromeButton : Button
    {
        private readonly Border3DSide dividers;
        private bool hovered;
        private bool pressed;

        internal ChromeButton(string label, Image icon, Border3DSide dividers)
        {
            this.dividers = dividers;
            AccessibleName = label;
            Image = icon;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle face = ClientRectangle;
            e.Graphics.FillRectangle(SystemBrushes.Control, face);
            if ((dividers & Border3DSide.Left) != 0)
            {
                ChromeBand.DrawDivider(e.Graphics, 0, 0, Height, false);
                face.X += ChromeBand.DividerSize;
                face.Width -= ChromeBand.DividerSize;
            }
            if ((dividers & Border3DSide.Right) != 0)
            {
                face.Width -= ChromeBand.DividerSize;
                ChromeBand.DrawDivider(e.Graphics, face.Right, 0, Height, false);
            }
            if (Enabled && hovered) ChromeBand.DrawHotButton(e.Graphics, face, pressed);
            ChromeBand.DrawIcon(e.Graphics, Image, face, SystemColors.Control, Enabled);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, face, SystemColors.ControlText, SystemColors.Control);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            pressed = false;
            Invalidate();
        }
    }
}
