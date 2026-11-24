using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SmallWebBrowser
{
    internal class TangoWindow : Form
    {
        private const int NcPaint = 0x0085;
        private const int NcActivate = 0x0086;
        private const int NcHitTest = 0x0084;
        private const int NcMouseMove = 0x00A0;
        private const int NcLeftDown = 0x00A1;
        private const int NcLeftDoubleClick = 0x00A3;
        private const int NcDrawNativeCaption = 0x00AE;
        private const int NcDrawNativeFrame = 0x00AF;
        private const int NcMouseLeave = 0x02A2;
        private const int WindowPositionChanged = 0x0047;
        private const int ClientMouseMove = 0x0200;
        private const int LeftUp = 0x0202;
        private const int CaptureChanged = 0x0215;
        private const int CancelMode = 0x001F;
        private const int SetText = 0x000C;
        private const int SysCommand = 0x0112;
        private const int MinimizeCommand = 0xF020;
        private const int MaximizeCommand = 0xF030;
        private const int CloseCommand = 0xF060;
        private const int RestoreCommand = 0xF120;
        private const int HitCaption = 2;
        private const int HitMinimize = 8;
        private const int HitMaximize = 9;
        private const int HitClose = 20;
        private const uint RedrawFrameAndChildren = 0x0001 | 0x0020 | 0x0080 | 0x0100 | 0x0400;

        private readonly TangoFrame frame = new TangoFrame();
        private bool supportsFrame;
        private bool canDrawFrame;
        private bool active;
        private int hovered;
        private int pressed;
        private Size frameRegionSize;

        protected override void OnHandleCreated(EventArgs e)
        {
            canDrawFrame = false;
            frameRegionSize = Size.Empty;
            base.OnHandleCreated(e);
            hovered = pressed = 0;
            active = ActiveForm == this;
            supportsFrame = EnableNonClientDrawing(Handle);
            canDrawFrame = supportsFrame && !SystemInformation.HighContrast;
            if (canDrawFrame) UpdateFrameRegion(false);
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            bool wasDrawingFrame = canDrawFrame;
            canDrawFrame = supportsFrame && !SystemInformation.HighContrast;
            base.OnSystemColorsChanged(e);
            if (!IsHandleCreated || wasDrawingFrame == canDrawFrame) return;
            if (canDrawFrame) UpdateFrameRegion(true);
            else if (!frameRegionSize.IsEmpty && SetWindowRgn(Handle, IntPtr.Zero, true) != 0)
                frameRegionSize = Size.Empty;
        }

        private void UpdateFrameRegion(bool redraw)
        {
            NativeRect bounds;
            if (IsIconic(Handle) || !GetWindowRect(Handle, out bounds)) return;
            var size = new Size(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            if (size == frameRegionSize || size.Width <= 0 || size.Height <= 0) return;

            // An explicit rectangular window region replaces the rounded mask from visual styles.
            IntPtr region = CreateRectRgn(0, 0, size.Width, size.Height);
            if (region == IntPtr.Zero) return;
            Size previousSize = frameRegionSize;
            frameRegionSize = size;
            if (SetWindowRgn(Handle, region, false) == 0)
            {
                frameRegionSize = previousSize;
                DeleteObject(region);
            }
            else if (redraw)
            {
                // Finish painting the newly exposed controls before the next live resize step.
                RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RedrawFrameAndChildren);
            }
        }

        private static bool EnableNonClientDrawing(IntPtr window)
        {
            if (Environment.OSVersion.Version.Major < 6) return true;
            // XP uses the GDI frame directly. On composited desktops, request GDI rendering for this window.
            int renderingDisabled = 1;
            return DwmSetWindowAttribute(window, 2, ref renderingDisabled, sizeof(int)) == 0;
        }

        protected override void WndProc(ref Message message)
        {
            if (!canDrawFrame)
            {
                base.WndProc(ref message);
                return;
            }

            switch (message.Msg)
            {
                case WindowPositionChanged:
                    // WM_SIZE and child layout run inside the native position change handler.
                    base.WndProc(ref message);
                    if (IsHandleCreated) UpdateFrameRegion(Visible);
                    return;
                case NcDrawNativeCaption:
                case NcDrawNativeFrame:
                    // These separate nonclient draws can overwrite the caption outside WM_NCPAINT.
                    message.Result = IntPtr.Zero;
                    return;
                case NcPaint:
                    if (PaintFrame(false))
                    {
                        message.Result = IntPtr.Zero;
                        return;
                    }
                    break;
                case NcActivate:
                    active = message.WParam != IntPtr.Zero;
                    if (!IsIconic(message.HWnd))
                    {
                        // Update the native activation state without drawing the stock caption over ours.
                        message.LParam = new IntPtr(-1);
                        base.WndProc(ref message);
                        PaintFrame(false);
                        return;
                    }
                    break;
                case NcHitTest:
                    base.WndProc(ref message);
                    int nativeHit = message.Result.ToInt32();
                    if (nativeHit == HitCaption || IsCaptionButton(nativeHit))
                    {
                        int button = ButtonAt(ScreenPoint(message.LParam));
                        message.Result = new IntPtr(button == 0 ? HitCaption : button);
                    }
                    return;
                case NcMouseMove:
                    int hit = message.WParam.ToInt32();
                    SetHovered(IsCaptionButton(hit) ? hit : 0);
                    return;
                case NcMouseLeave:
                    SetHovered(0);
                    return;
                case NcLeftDown:
                case NcLeftDoubleClick:
                    int target = message.WParam.ToInt32();
                    if (IsCaptionButton(target))
                    {
                        pressed = hovered = target;
                        Capture = true;
                        PaintFrame(true);
                        return;
                    }
                    break;
                case ClientMouseMove:
                    if (pressed != 0)
                    {
                        SetHovered(ButtonAt(MousePosition));
                        return;
                    }
                    break;
                case LeftUp:
                    if (pressed != 0)
                    {
                        ClickCaptionButton();
                        return;
                    }
                    break;
                case CaptureChanged:
                case CancelMode:
                    if (pressed != 0)
                    {
                        pressed = hovered = 0;
                        PaintFrame(true);
                    }
                    break;
                case SetText:
                    base.WndProc(ref message);
                    PaintFrame(true);
                    return;
            }
            base.WndProc(ref message);
        }

        private void SetHovered(int button)
        {
            if (hovered == button) return;
            hovered = button;
            if (button != 0 && pressed == 0) TrackCaptionLeave();
            PaintFrame(true);
        }

        private void TrackCaptionLeave()
        {
            var tracking = new MouseTracking
            {
                Size = Marshal.SizeOf(typeof(MouseTracking)),
                Flags = 0x12, // TME_LEAVE | TME_NONCLIENT
                Window = Handle
            };
            TrackMouseEvent(ref tracking);
        }

        private void ClickCaptionButton()
        {
            int released = ButtonAt(MousePosition);
            int original = pressed;
            pressed = 0;
            hovered = released;
            Capture = false;
            if (hovered != 0) TrackCaptionLeave();
            PaintFrame(true);
            if (released != original) return;

            int command = original == HitClose ? CloseCommand : original == HitMinimize ? MinimizeCommand :
                IsZoomed(Handle) ? RestoreCommand : MaximizeCommand;
            SendMessage(Handle, SysCommand, new IntPtr(command), IntPtr.Zero);
        }

        private static bool IsCaptionButton(int hit)
        {
            return hit == HitClose || hit == HitMaximize || hit == HitMinimize;
        }

        private static Point ScreenPoint(IntPtr coordinates)
        {
            long packed = coordinates.ToInt64();
            return new Point(unchecked((short)packed), unchecked((short)(packed >> 16)));
        }

        private int ButtonAt(Point screenPoint)
        {
            Rectangle window, client;
            if (!GetBounds(out window, out client)) return 0;
            Rectangle caption = CaptionBounds(window, client, IsZoomed(Handle));
            Point point = new Point(screenPoint.X - window.X, screenPoint.Y - window.Y);
            if (ButtonBounds(caption, HitClose).Contains(point)) return HitClose;
            if (ButtonBounds(caption, HitMaximize).Contains(point)) return HitMaximize;
            if (ButtonBounds(caption, HitMinimize).Contains(point)) return HitMinimize;
            return 0;
        }

        private bool GetBounds(out Rectangle window, out Rectangle client)
        {
            window = client = Rectangle.Empty;
            NativeRect outer;
            NativeRect inner;
            Point origin = Point.Empty;
            IntPtr handle = Handle;
            if (!GetWindowRect(handle, out outer) || !GetClientRect(handle, out inner) ||
                !ClientToScreen(handle, ref origin)) return false;
            window = Rectangle.FromLTRB(outer.Left, outer.Top, outer.Right, outer.Bottom);
            client = new Rectangle(origin.X - window.X, origin.Y - window.Y, inner.Right, inner.Bottom);
            return client.Top > 0 && new Rectangle(Point.Empty, window.Size).Contains(client);
        }

        private Rectangle CaptionBounds(Rectangle window, Rectangle client, bool maximized)
        {
            if (!maximized) return new Rectangle(0, 0, window.Width, client.Top);
            int top = Math.Max(0, Screen.FromHandle(Handle).WorkingArea.Top - window.Top);
            return Rectangle.FromLTRB(client.Left, top, client.Right, Math.Max(top, client.Top));
        }

        private static Rectangle ButtonBounds(Rectangle caption, int button)
        {
            const int buttonWidth = 21;
            int gap = button == HitClose ? 0 : button == HitMaximize ? 1 : 2;
            int height = Math.Max(0, Math.Min(21, caption.Height - 4));
            return new Rectangle(caption.Right - 4 - buttonWidth - 24 * gap,
                caption.Top + (caption.Height - height) / 2, buttonWidth, height);
        }

        private bool PaintFrame(bool captionOnly)
        {
            if (!Visible || IsIconic(Handle)) return false;
            Rectangle window, client;
            if (!GetBounds(out window, out client)) return false;

            bool maximized = IsZoomed(Handle);
            Rectangle caption = CaptionBounds(window, client, maximized);
            if (caption.Width <= 0 || caption.Height <= 0) return false;
            IntPtr dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return false;
            try
            {
                ExcludeClipRect(dc, client.Left, client.Top, client.Right, client.Bottom);
                frame.DrawCaption(dc, caption, Text, ShowIcon ? Icon : null, active, maximized, hovered, pressed);
                if (!captionOnly && !maximized)
                    frame.DrawBorders(dc, window.Size, client, active);
            }
            finally { ReleaseDC(Handle, dc); }
            return true;
        }

        private static void UsePixelScaling(Graphics graphics)
        {
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) frame.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseTracking
        {
            internal int Size, Flags;
            internal IntPtr Window;
            internal int HoverTime;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr window, ref Point point);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern int ExcludeClipRect(IntPtr dc, int left, int top, int right, int bottom);

        [DllImport("user32.dll")]
        private static extern bool TrackMouseEvent(ref MouseTracking tracking);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private sealed class TangoFrame : IDisposable
        {
            private static readonly Bitmap captionImage = Load("Caption");
            private static readonly Bitmap maximizedImage = Load("Maximized");
            private static readonly Bitmap leftImage = Load("Left");
            private static readonly Bitmap rightImage = Load("Right");
            private static readonly Bitmap bottomImage = Load("Bottom");
            private static readonly Bitmap buttonImage = Load("Button");
            private static readonly Bitmap closeButtonImage = Load("CloseButton");
            private static readonly Bitmap closeGlyph = Load("Close");
            private static readonly Bitmap minGlyph = Load("Minimize");
            private static readonly Bitmap maxGlyph = Load("Maximize");
            private static readonly Bitmap restoreGlyph = Load("Restore");

            private readonly Font font = new Font("Verdana", 8, FontStyle.Bold);
            private readonly SolidBrush activeFill = new SolidBrush(Color.FromArgb(52, 101, 164));
            private readonly SolidBrush inactiveFill = new SolidBrush(Color.FromArgb(114, 159, 207));
            private FrameBitmap buffer;
            private FrameBitmap borders;
            private Size paintedSize;
            private string paintedTitle;
            private Icon paintedIcon;
            private int paintedState;
            private bool disposed;

            private static Bitmap Load(string name)
            {
                using (Stream stream = typeof(TangoFrame).Assembly.GetManifestResourceStream(
                    "SmallWebBrowser.TangoFrame." + name + ".png"))
                using (Image image = Image.FromStream(stream))
                    return new Bitmap(image);
            }

            internal void DrawCaption(IntPtr dc, Rectangle bounds, string title, Icon icon, bool active,
                bool maximized, int hovered, int pressed)
            {
                int state = (active ? 1 : 0) | (maximized ? 2 : 0) | (hovered << 2) | (pressed << 7);
                if (buffer == null || buffer.Width < bounds.Width || buffer.Height != bounds.Height)
                {
                    // Reserve extra width so dragging the resize edge does not allocate a bitmap for each pixel.
                    var replacement = new FrameBitmap((bounds.Width + 255) / 256 * 256, bounds.Height);
                    if (buffer != null) buffer.Dispose();
                    buffer = replacement;
                    paintedSize = Size.Empty;
                }
                if (paintedSize != bounds.Size || paintedTitle != title || paintedIcon != icon || paintedState != state)
                {
                    using (Graphics caption = buffer.OpenGraphics())
                    {
                        UsePixelScaling(caption);
                        RenderCaption(caption, new Rectangle(Point.Empty, bounds.Size), title, icon, active, maximized, hovered, pressed);
                    }
                    paintedSize = bounds.Size;
                    paintedTitle = title;
                    paintedIcon = icon;
                    paintedState = state;
                }
                buffer.Copy(dc, bounds, new Rectangle(Point.Empty, bounds.Size));
            }

            private void RenderCaption(Graphics graphics, Rectangle bounds, string title, Icon icon, bool active,
                bool maximized, int hovered, int pressed)
            {
                graphics.FillRectangle(active ? activeFill : inactiveFill, bounds);
                Bitmap image = maximized ? maximizedImage : captionImage;
                DrawHorizontal(graphics, image, bounds, Sprite(image, 2, active ? 0 : 1), maximized ? 1 : 3);

                int textLeft = 7;
                if (icon != null)
                {
                    graphics.DrawIcon(icon, new Rectangle(6, (bounds.Height - 16) / 2, 16, 16));
                    textLeft = 28;
                }
                int titleWidth = ButtonBounds(bounds, HitMinimize).Left - textLeft - 5;
                if (titleWidth > 0)
                {
                    var titleBounds = new Rectangle(textLeft, 0, titleWidth, bounds.Height);
                    const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                    if (active)
                    {
                        Rectangle shadow = titleBounds;
                        shadow.Offset(1, 1);
                        TextRenderer.DrawText(graphics, title, font, shadow, Color.FromArgb(32, 74, 135), flags);
                    }
                    TextRenderer.DrawText(graphics, title, font, titleBounds, Color.White, flags);
                }

                DrawButton(graphics, bounds, HitMinimize, minGlyph, active, hovered, pressed);
                DrawButton(graphics, bounds, HitMaximize, maximized ? restoreGlyph : maxGlyph, active, hovered, pressed);
                DrawButton(graphics, bounds, HitClose, closeGlyph, active, hovered, pressed);
            }

            private static void DrawButton(Graphics graphics, Rectangle caption, int button, Bitmap glyph,
                bool active, int hovered, int pressed)
            {
                Rectangle bounds = ButtonBounds(caption, button);
                int index = (active ? 0 : 4) + (hovered != button ? 0 : pressed == button ? 2 : 1);
                Bitmap image = button == HitClose ? closeButtonImage : buttonImage;
                DrawPart(graphics, image, bounds, Sprite(image, 8, index));
                Rectangle source = Sprite(glyph, 8, index);
                var target = new Rectangle(bounds.X + (bounds.Width - source.Width) / 2,
                    bounds.Y + (bounds.Height - source.Height) / 2, source.Width, source.Height);
                DrawPart(graphics, glyph, target, source);
            }

            internal void DrawBorders(IntPtr dc, Size window, Rectangle client, bool active)
            {
                if (borders == null) borders = CreateBorders();
                int state = active ? 0 : 1;
                var left = new Rectangle(0, client.Top, client.Left, client.Height);
                var right = new Rectangle(client.Right, client.Top, window.Width - client.Right, client.Height);
                var bottom = new Rectangle(0, client.Bottom, window.Width, window.Height - client.Bottom);
                borders.Copy(dc, left, Sprite(leftImage, 2, state));
                Rectangle rightSource = Sprite(rightImage, 2, state);
                rightSource.Offset(leftImage.Width, 0);
                borders.Copy(dc, right, rightSource);
                Rectangle bottomSource = Sprite(bottomImage, 2, state);
                bottomSource.Offset(leftImage.Width + rightImage.Width, 0);
                const int edge = 3;
                borders.Copy(dc, new Rectangle(0, bottom.Y, edge, bottom.Height),
                    new Rectangle(bottomSource.X, bottomSource.Y, edge, bottomSource.Height));
                borders.Copy(dc, new Rectangle(edge, bottom.Y, bottom.Width - 2 * edge, bottom.Height),
                    new Rectangle(bottomSource.X + edge, bottomSource.Y, bottomSource.Width - 2 * edge, bottomSource.Height));
                borders.Copy(dc, new Rectangle(bottom.Right - edge, bottom.Y, edge, bottom.Height),
                    new Rectangle(bottomSource.Right - edge, bottomSource.Y, edge, bottomSource.Height));
            }

            private FrameBitmap CreateBorders()
            {
                var atlas = new FrameBitmap(leftImage.Width + rightImage.Width + bottomImage.Width, leftImage.Height);
                using (Graphics graphics = atlas.OpenGraphics())
                {
                    UsePixelScaling(graphics);
                    for (int state = 0; state < 2; state++)
                    {
                        Brush fill = state == 0 ? activeFill : inactiveFill;
                        RenderBorder(graphics, leftImage, 0, state, fill);
                        RenderBorder(graphics, rightImage, leftImage.Width, state, fill);
                        RenderBorder(graphics, bottomImage, leftImage.Width + rightImage.Width, state, fill);
                    }
                }
                return atlas;
            }

            private static void RenderBorder(Graphics graphics, Bitmap image, int x, int state, Brush fill)
            {
                Rectangle source = Sprite(image, 2, state);
                Rectangle dest = source;
                dest.Offset(x, 0);
                graphics.FillRectangle(fill, dest);
                DrawPart(graphics, image, dest, source);
            }

            private static Rectangle Sprite(Bitmap image, int count, int index)
            {
                int height = image.Height / count;
                return new Rectangle(0, index * height, image.Width, height);
            }

            private static void DrawPart(Graphics graphics, Bitmap image, Rectangle dest, Rectangle source)
            {
                if (dest.Width <= 0 || dest.Height <= 0) return;
                graphics.DrawImage(image, dest, source, GraphicsUnit.Pixel);
            }

            private static void DrawHorizontal(Graphics graphics, Bitmap image, Rectangle dest, Rectangle source, int edge)
            {
                if (dest.Width <= 2 * edge) return;
                DrawPart(graphics, image, new Rectangle(dest.X, dest.Y, edge, dest.Height),
                    new Rectangle(source.X, source.Y, edge, source.Height));
                DrawPart(graphics, image, new Rectangle(dest.X + edge, dest.Y, dest.Width - 2 * edge, dest.Height),
                    new Rectangle(source.X + edge, source.Y, source.Width - 2 * edge, source.Height));
                DrawPart(graphics, image, new Rectangle(dest.Right - edge, dest.Y, edge, dest.Height),
                    new Rectangle(source.Right - edge, source.Y, edge, source.Height));
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (buffer != null) buffer.Dispose();
                if (borders != null) borders.Dispose();
                font.Dispose();
                activeFill.Dispose();
                inactiveFill.Dispose();
            }
        }

        private sealed class FrameBitmap : IDisposable
        {
            private const int CopyPixels = 0x00CC0020;
            private readonly IntPtr dc;
            private readonly IntPtr bitmap;
            private readonly IntPtr previous;
            private readonly Bitmap pixels;

            internal FrameBitmap(int width, int height)
            {
                var info = new BitmapHeader
                {
                    Size = Marshal.SizeOf(typeof(BitmapHeader)), Width = width, Height = -height,
                    Planes = 1, Bits = 32
                };
                dc = CreateCompatibleDC(IntPtr.Zero);
                IntPtr bits;
                bitmap = CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
                if (dc == IntPtr.Zero || bitmap == IntPtr.Zero)
                {
                    var error = new Win32Exception();
                    Dispose();
                    throw error;
                }
                previous = SelectObject(dc, bitmap);
                try { pixels = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, bits); }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal int Width { get { return pixels.Width; } }
            internal int Height { get { return pixels.Height; } }

            internal Graphics OpenGraphics() { return Graphics.FromImage(pixels); }

            internal void Copy(IntPtr target, Rectangle dest, Rectangle source)
            {
                if (dest.Width <= 0 || dest.Height <= 0) return;
                if (dest.Size == source.Size)
                    BitBlt(target, dest.X, dest.Y, dest.Width, dest.Height, dc, source.X, source.Y, CopyPixels);
                else
                    StretchBlt(target, dest.X, dest.Y, dest.Width, dest.Height, dc, source.X, source.Y,
                        source.Width, source.Height, CopyPixels);
            }

            public void Dispose()
            {
                if (pixels != null) pixels.Dispose();
                if (previous != IntPtr.Zero) SelectObject(dc, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                if (dc != IntPtr.Zero) DeleteDC(dc);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct BitmapHeader
            {
                internal int Size, Width, Height;
                internal short Planes, Bits;
                internal int Compression, ImageSize, XPixelsPerMeter, YPixelsPerMeter, ColorsUsed, ColorsImportant;
            }

            [DllImport("gdi32.dll", SetLastError = true)]
            private static extern IntPtr CreateCompatibleDC(IntPtr dc);

            [DllImport("gdi32.dll", SetLastError = true)]
            private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info, uint usage,
                out IntPtr bits, IntPtr section, uint offset);

            [DllImport("gdi32.dll")]
            private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

            [DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr dc);

            [DllImport("gdi32.dll")]
            private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height,
                IntPtr source, int sourceX, int sourceY, int operation);

            [DllImport("gdi32.dll")]
            private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height,
                IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int operation);
        }
    }
}
