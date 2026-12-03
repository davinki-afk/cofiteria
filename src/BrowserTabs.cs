using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class BrowserTabs : TabControl
    {
        private const int LeftButtonDown = 0x0201;
        private const int LeftButtonUp = 0x0202;
        private const int LeftButtonDoubleClick = 0x0203;
        private const int HeaderFaceHeight = ChromeBand.RowHeight - ChromeBand.DividerSize;
        private readonly TabPage addPage = new TabPage("+") { ToolTipText = Localizer.Get("NewTabTip") };
        private TabPage pressedAction;
        private Point? hoverLocation;

        internal event Action AddRequested;
        internal event Action<TabPage> CloseRequested;

        internal BrowserTabs()
        {
            Dock = DockStyle.Fill;
            Margin = new Padding(0);
            // Keep native tab widths and overflow scrolling while painting the compact strip.
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ShowToolTips = true;
            Padding = new Point(12, 0);
            ItemSize = new Size(0, HeaderFaceHeight);
        }

        public override Rectangle DisplayRectangle
        {
            get
            {
                Rectangle client = ClientRectangle;
                int top = Math.Min(client.Height, 2 * ChromeBand.RowHeight);
                int height = Math.Max(0, client.Height - top - ChromeBand.DividerSize);
                return new Rectangle(0, top, client.Width, height);
            }
        }

        internal int PageCount { get { return TabCount == 0 ? 0 : TabCount - 1; } }

        internal void AppendPage(TabPage page)
        {
            // Append to the native control, then put the add button back at the end.
            if (TabCount != 0) TabPages.Remove(addPage);
            TabPages.Add(page);
            TabPages.Add(addPage);
        }

        protected override void OnSelecting(TabControlCancelEventArgs e)
        {
            base.OnSelecting(e);
            // Keep the trailing add button out of native keyboard tab selection.
            if (e.TabPage == addPage) e.Cancel = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle content = DisplayRectangle;
            Rectangle strip = new Rectangle(0, 0, ClientSize.Width, content.Top);
            e.Graphics.FillRectangle(SystemBrushes.Control, strip);
            e.Graphics.FillRectangle(SystemBrushes.Window, content);
            if (content.Height > 0)
                ChromeBand.DrawDivider(e.Graphics, 0, content.Bottom, content.Width, true);

            for (int index = 0; index < TabCount; index++)
            {
                Rectangle bounds = HeaderBounds(index);
                if (bounds.IntersectsWith(e.ClipRectangle))
                    PaintHeader(e.Graphics, index, bounds);
            }
            ChromeBand.DrawDivider(e.Graphics, 0, HeaderFaceHeight, strip.Width, true);
        }

        private Rectangle HeaderBounds(int index)
        {
            Rectangle bounds = GetTabRect(index);
            int left = index == 0 ? Math.Min(0, bounds.Left) : bounds.Left;
            int width = bounds.Right - left;
            if (TabPages[index] == addPage) width = Math.Min(width, ChromeBand.ButtonWidth);
            return new Rectangle(left, 0, width, HeaderFaceHeight);
        }

        private static Rectangle ActionBounds(Rectangle face, bool add)
        {
            if (add) return face;
            int width = Math.Min(ChromeBand.ButtonWidth - ChromeBand.DividerSize, face.Width);
            return new Rectangle(face.Right - width, face.Top, width, face.Height);
        }

        private static Rectangle FaceBounds(Rectangle header)
        {
            header.Width = Math.Max(0, header.Width - ChromeBand.DividerSize);
            return header;
        }

        private void PaintHeader(Graphics graphics, int index, Rectangle bounds)
        {
            TabPage page = TabPages[index];
            bool add = page == addPage;
            bool selected = index == SelectedIndex;
            Rectangle face = FaceBounds(bounds);
            bool highContrast = SystemInformation.HighContrast;
            Color faceColor = selected ? (highContrast ? SystemColors.Highlight : SystemColors.Window) : SystemColors.Control;
            Color textColor = selected ? (highContrast ? SystemColors.HighlightText : SystemColors.WindowText) : SystemColors.ControlText;
            using (var fill = new SolidBrush(faceColor))
                graphics.FillRectangle(fill, face);
            ChromeBand.DrawDivider(graphics, face.Right, face.Top, face.Height, false);

            Rectangle button = ActionBounds(face, add);
            if (!add)
            {
                Rectangle label = new Rectangle(face.Left + 5, face.Top, button.Left - face.Left - 8, face.Height);
                if (label.Width > 0)
                {
                    using (var brush = new SolidBrush(textColor))
                    using (var format = StringFormat.GenericTypographic)
                    {
                        format.FormatFlags = StringFormatFlags.NoWrap;
                        format.LineAlignment = StringAlignment.Center;
                        format.Trimming = StringTrimming.EllipsisCharacter;
                        TextRenderingHint previousHint = graphics.TextRenderingHint;
                        graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
                        graphics.DrawString(page.Text, Font, brush, label, format);
                        graphics.TextRenderingHint = previousHint;
                    }
                    if (selected && Focused && ShowFocusCues)
                        ControlPaint.DrawFocusRectangle(graphics, label, textColor, faceColor);
                }
            }

            if (hoverLocation.HasValue && button.Contains(hoverLocation.Value))
                ChromeBand.DrawHotButton(graphics, button, page == pressedAction);
            ChromeBand.DrawIcon(graphics, add ? BrowserIcons.Add : BrowserIcons.Close, button, faceColor, true);
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            Invalidate();
        }

        private TabPage HitTest(Point? point, bool actionOnly)
        {
            if (!point.HasValue || point.Value.Y < 0 || point.Value.Y >= HeaderFaceHeight) return null;
            for (int index = 0; index < TabCount; index++)
            {
                Rectangle bounds = HeaderBounds(index);
                if (!bounds.Contains(point.Value)) continue;
                TabPage page = TabPages[index];
                Rectangle face = FaceBounds(bounds);
                Rectangle target = actionOnly ? ActionBounds(face, page == addPage) : face;
                if (target.Contains(point.Value)) return page;
            }
            return null;
        }

        protected override void WndProc(ref Message message)
        {
            // Intercept close clicks before the native control selects the tab under the mouse.
            if (message.Msg == LeftButtonDown || message.Msg == LeftButtonDoubleClick)
            {
                Point point = MousePoint(message.LParam);
                TabPage action = HitTest(point, true);
                if (action != null)
                {
                    pressedAction = action;
                    SetHoverLocation(point);
                    Capture = true;
                    InvalidateHeader(action);
                    return;
                }
                if (point.Y < DisplayRectangle.Top)
                {
                    TabPage page = HitTest(point, false);
                    if (page != null)
                    {
                        Focus();
                        SelectedTab = page;
                    }
                    return;
                }
            }
            else if (message.Msg == LeftButtonUp && pressedAction != null)
            {
                TabPage action = pressedAction;
                pressedAction = null;
                Capture = false;
                InvalidateHeader(action);
                if (action == HitTest(MousePoint(message.LParam), true))
                {
                    if (action == addPage)
                    {
                        if (AddRequested != null) AddRequested();
                    }
                    else if (CloseRequested != null) CloseRequested(action);
                    Invalidate();
                }
                return;
            }
            base.WndProc(ref message);
        }

        private static Point MousePoint(IntPtr parameter)
        {
            int value = parameter.ToInt32();
            return new Point(unchecked((short)value), unchecked((short)(value >> 16)));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture)
            {
                TabPage action = pressedAction;
                pressedAction = null;
                InvalidateHeader(action);
            }
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHoverLocation(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            SetHoverLocation(null);
            base.OnMouseLeave(e);
        }

        private void SetHoverLocation(Point? point)
        {
            TabPage previous = HitTest(hoverLocation, true);
            TabPage page = HitTest(point, true);
            hoverLocation = point;
            if (previous != page)
            {
                InvalidateHeader(previous);
                InvalidateHeader(page);
            }
        }

        private void InvalidateHeader(TabPage page)
        {
            if (page == null || !IsHandleCreated) return;
            int index = TabPages.IndexOf(page);
            if (index >= 0) Invalidate(HeaderBounds(index));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Middle) return;
            TabPage page = HitTest(e.Location, false);
            if (page != null && page != addPage && CloseRequested != null) CloseRequested(page);
        }
    }
}
