using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class DocumentView : RichTextBox
    {
        private const int SetCursor = 0x0020;
        private const int HitClient = 1;
        private const int GetOleInterface = 0x043C;
        private const int GetScrollPosition = 0x04DD;
        private const int SetScrollPosition = 0x04DE;
        private const int RangeStartInClient = 32 | 256 | 512; // tomStart | tomClientCoord | tomAllowOffClient
        private const int RightEdge = 2; // TA_RIGHT
        private const int BottomRight = 8 | RightEdge; // TA_BOTTOM | TA_RIGHT

        private sealed class LinkRange
        {
            internal int Start;
            internal int End;
            internal Line Line;
        }

        private readonly List<LinkRange> links = new List<LinkRange>();
        private IntPtr hitRange;
        private ReadCharacter readCharacter;
        private SetTextRange setTextRange;
        private ReadPoint readPoint;
        private LinkRange pressedLink;
        private Point pressPoint;

        internal event Action<Line, bool> LinkOpened;
        internal event Action<Uri> LinkHovered;

        internal DocumentView()
        {
            Dock = DockStyle.Fill;
            ReadOnly = true;
            DetectUrls = false;
            HideSelection = false;
            BackColor = SystemColors.Window;
            ForeColor = SystemColors.WindowText;
            BorderStyle = BorderStyle.None;
            ScrollBars = RichTextBoxScrollBars.Vertical;
            AccessibleName = Localizer.Get("PageContent");
        }

        internal void ShowPage(Page page, PageAppearance appearance, bool preservePosition = false,
            Dictionary<string, PageImage> images = null)
        {
            links.Clear();
            pressedLink = null;
            if (!appearance.ShowImagesInline) images = null;
            int imageWidth = Math.Max(1, ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 24);
            Color textColor = appearance.TextColor ?? SystemColors.WindowText;
            var rtf = new StringBuilder(@"{\rtf1\ansi\uc1\deff0{\fonttbl{\f0 ");
            foreach (char value in appearance.FontFamily ?? "Tahoma")
            {
                if (value == ';') rtf.Append(@"\u59?");
                else if (!Char.IsControl(value)) AppendCharacter(rtf, value);
            }
            rtf.Append(@";}{\f1 Courier New;}}{\colortbl ;");
            AppendColor(rtf, textColor);
            AppendColor(rtf, appearance.EffectiveLinkColor);
            rtf.Append('}');
            int position = 0;
            bool firstLine = true;
            foreach (Line line in page.Lines)
            {
                if (!firstLine)
                {
                    rtf.Append("\\par\n");
                    position++;
                }
                firstLine = false;
                rtf.Append(@"\pard\li180\ri180\plain\f0\fs21\cf1 ");
                switch (line.Style)
                {
                    case LineStyle.Heading:
                        rtf.Append(@"\sb220\sa120\b\fs36 ");
                        break;
                    case LineStyle.Subheading:
                        rtf.Append(@"\sb140\sa60\b\fs27 ");
                        break;
                    case LineStyle.List:
                        rtf.Append(@"\li380 ");
                        break;
                    case LineStyle.Quote:
                        rtf.Append(@"\li380\i ");
                        break;
                    case LineStyle.Preformatted:
                        rtf.Append(@"\f1\fs20 ");
                        break;
                }
                string text = line.Text.Replace("\r\n", "\n").Replace('\r', '\n');
                if (line.Link != null)
                {
                    rtf.Append(@"\cf2\ul ");
                    if (line.InputLink) text += "…";
                }
                int start = position;
                foreach (char value in text)
                {
                    if (value == '\n') rtf.Append(@"\par ");
                    else if (value == '\t') rtf.Append(@"\tab ");
                    else if (Char.IsControl(value)) continue;
                    else AppendCharacter(rtf, value);
                    position++;
                }
                if (line.Link != null && position > start)
                    links.Add(new LinkRange { Start = start, End = position, Line = line });
                PageImage image;
                if (images != null && line.Link != null && !line.InputLink &&
                    images.TryGetValue(line.Link.OriginalString, out image))
                {
                    AppendImage(rtf, image, imageWidth);
                    position += 2; // The paragraph break and the embedded object each occupy one character.
                }
            }
            PageImage directImage;
            if (page.IsImage && images != null && images.TryGetValue(page.Location.OriginalString, out directImage))
                AppendImage(rtf, directImage, imageWidth);
            rtf.Append('}');
            bool restorePosition = preservePosition && IsHandleCreated;
            int selectionStart = restorePosition ? SelectionStart : 0;
            int selectionLength = restorePosition ? SelectionLength : 0;
            var scrollPosition = Point.Empty;
            if (restorePosition) SendMessage(Handle, GetScrollPosition, IntPtr.Zero, ref scrollPosition);
            bool suspendRedraw = IsHandleCreated && Visible;
            if (suspendRedraw) SendMessage(Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); // WM_SETREDRAW
            try
            {
                BackColor = appearance.BackgroundColor ?? SystemColors.Window;
                ForeColor = textColor;
                Rtf = rtf.ToString();
                Select(selectionStart, selectionLength);
                if (restorePosition) SendMessage(Handle, SetScrollPosition, IntPtr.Zero, ref scrollPosition);
                else ScrollToCaret();
            }
            finally
            {
                if (suspendRedraw)
                {
                    SendMessage(Handle, 0x000B, new IntPtr(1), IntPtr.Zero);
                    Invalidate();
                }
            }
        }

        private static void AppendImage(StringBuilder rtf, PageImage image, int width)
        {
            rtf.Append(@"\par\pard\li180\ri180\plain ");
            image.AppendRtf(rtf, width);
        }

        private static void AppendCharacter(StringBuilder rtf, char value)
        {
            if (value >= 127)
                rtf.Append(@"\u").Append(((short)value).ToString(CultureInfo.InvariantCulture)).Append('?');
            else
            {
                if (value == '\\' || value == '{' || value == '}') rtf.Append('\\');
                rtf.Append(value);
            }
        }

        private static void AppendColor(StringBuilder rtf, Color color)
        {
            rtf.Append(@"\red").Append(color.R).Append(@"\green").Append(color.G)
                .Append(@"\blue").Append(color.B).Append(';');
        }

        private LinkRange AtIndex(int index)
        {
            int first = 0;
            int last = links.Count - 1;
            while (first <= last)
            {
                int middle = first + (last - first) / 2;
                LinkRange link = links[middle];
                if (index < link.Start) last = middle - 1;
                else if (index >= link.End) first = middle + 1;
                else return link;
            }
            return null;
        }

        private int TextIndexAtPoint(Point point)
        {
            if (!ClientRectangle.Contains(point) || TextLength == 0) return -1;
            if (hitRange == IntPtr.Zero) InitializeHitRange();
            if (hitRange == IntPtr.Zero) return -1;
            int index = GetCharIndexFromPosition(point);
            // Rich Edit can return the character to the right of a click inside a glyph.
            if (ContainsCharacter(index, point)) return index;
            return index > 0 && ContainsCharacter(index - 1, point) ? index - 1 : -1;
        }

        private bool ContainsCharacter(int index, Point point)
        {
            if (setTextRange(hitRange, index, index + 1) < 0) return false;
            int character;
            if (readCharacter(hitRange, out character) != 0 || character == '\r' || character == '\n')
                return false;
            Point start = GetPositionFromCharIndex(index);
            int right, bottom;
            if (readPoint(hitRange, RangeStartInClient | BottomRight, out right, out bottom) != 0)
            {
                // Older Rich Edit rejects the bottom corner of a partially visible character.
                int top;
                if (readPoint(hitRange, RangeStartInClient | RightEdge, out right, out top) != 0) return false;
                bottom = ClientSize.Height;
            }
            // TOM's right edge can exclude the advance space between glyphs.
            // Use the next insertion position to cover the entire character cell.
            Point next = GetPositionFromCharIndex(index + 1);
            if (next.Y == start.Y) right = next.X;
            return Rectangle.FromLTRB(start.X, start.Y, right, bottom).Contains(point);
        }

        private LinkRange AtPoint(Point point)
        {
            return links.Count == 0 ? null : AtIndex(TextIndexAtPoint(point));
        }

        private void InitializeHitRange()
        {
            IntPtr ole;
            if (SendMessage(Handle, GetOleInterface, IntPtr.Zero, out ole) == IntPtr.Zero) return;
            try
            {
                var documentId = new Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"); // ITextDocument
                IntPtr document;
                if (Marshal.QueryInterface(ole, ref documentId, out document) != 0) return;
                try
                {
                    var createRange = (CreateTextRange)TextMethod(document, 24, typeof(CreateTextRange)); // ITextDocument::Range
                    IntPtr range;
                    int result = createRange(document, 0, 0, out range);
                    if (range == IntPtr.Zero) return;
                    try
                    {
                        if (result != 0) return;
                        readCharacter = (ReadCharacter)TextMethod(range, 9, typeof(ReadCharacter)); // ITextRange::GetChar
                        setTextRange = (SetTextRange)TextMethod(range, 28, typeof(SetTextRange)); // ITextRange::SetRange
                        readPoint = (ReadPoint)TextMethod(range, 54, typeof(ReadPoint)); // ITextRange::GetPoint
                        hitRange = range;
                        range = IntPtr.Zero;
                    }
                    finally { if (range != IntPtr.Zero) Marshal.Release(range); }
                }
                finally { Marshal.Release(document); }
            }
            finally { Marshal.Release(ole); }
        }

        private static Delegate TextMethod(IntPtr instance, int slot, Type type)
        {
            IntPtr table = Marshal.ReadIntPtr(instance);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), type);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hitRange != IntPtr.Zero)
            {
                Marshal.Release(hitRange);
                hitRange = IntPtr.Zero;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == SetCursor && message.WParam == message.HWnd &&
                (message.LParam.ToInt64() & 0xFFFF) == HitClient)
            {
                int index = TextIndexAtPoint(PointToClient(MousePosition));
                Cursor.Current = index < 0 ? Cursors.Arrow : AtIndex(index) == null ? Cursors.IBeam : Cursors.Hand;
                message.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref message);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            LinkRange link = AtPoint(e.Location);
            if (LinkHovered != null) LinkHovered(link == null ? null : link.Line.Link);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (LinkHovered != null) LinkHovered(null);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            pressedLink = AtPoint(e.Location);
            pressPoint = e.Location;
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressedLink != null && pressedLink == AtPoint(e.Location) && LinkOpened != null &&
                Math.Abs(e.X - pressPoint.X) < 5 && Math.Abs(e.Y - pressPoint.Y) < 5 &&
                (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle))
                LinkOpened(pressedLink.Line, e.Button == MouseButtons.Middle || (ModifierKeys & Keys.Control) != 0);
            pressedLink = null;
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab)) && links.Count > 0)
            {
                bool forward = keyData == Keys.Tab;
                int start = SelectionStart;
                int index = forward
                    ? links.FindIndex(link => link.Start >= start + SelectionLength)
                    : links.FindLastIndex(link => link.Start < start);
                if (index >= 0)
                {
                    LinkRange next = links[index];
                    Select(next.Start, next.End - next.Start);
                    ScrollToCaret();
                    if (LinkHovered != null) LinkHovered(next.Line.Link);
                    return true;
                }
            }
            LinkRange selected = AtIndex(SelectionStart);
            if (keyData == Keys.Enter && selected != null && LinkOpened != null)
            {
                LinkOpened(selected.Line, false);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, out IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref Point lParam);

        // Text Object Model vtable methods, including the IUnknown and IDispatch slots.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTextRange(IntPtr document, int start, int end, out IntPtr range);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReadCharacter(IntPtr range, out int character);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetTextRange(IntPtr range, int start, int end);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReadPoint(IntPtr range, int flags, out int x, out int y);
    }
}
