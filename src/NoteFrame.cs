using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;
using PixelRect = System.Drawing.Rectangle;
using PixelSize = System.Drawing.Size;
using PixelPoint = System.Drawing.Point;

namespace LightNote
{
    [Flags]
    internal enum FramePart { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, Move = 16 }

    // Only the caption shares a click with a drag. Once the pointer leaves the
    // system drag rectangle it stays a drag, even if it returns to the origin.
    internal struct CaptionPress
    {
        public bool Pending { get; private set; }
        public void Begin() { Pending = true; }
        public bool Wait(int dx, int dy, double scale)
        {
            if (Pending && (Math.Abs(dx) >= SystemParameters.MinimumHorizontalDragDistance * scale ||
                Math.Abs(dy) >= SystemParameters.MinimumVerticalDragDistance * scale)) Pending = false;
            return Pending;
        }
        public bool Finish(bool released)
        {
            bool click = Pending && released;
            Pending = false;
            return click;
        }
    }

    internal static class FrameMath
    {
        public static FramePart Hit(double x, double y, double width, double height)
        {
            if (x < 0 || y < 0 || x > width || y > height) return FramePart.None;
            double right = width - x, bottom = height - y;
            if (right <= 21 && bottom <= 21) return FramePart.Bottom | FramePart.Right;
            if (Math.Min(x, right) <= 14 && Math.Min(y, bottom) <= 14)
                return (x < right ? FramePart.Left : FramePart.Right) | (y < bottom ? FramePart.Top : FramePart.Bottom);
            if (x <= 5) return FramePart.Left;
            if (right <= 5) return FramePart.Right;
            if (y <= 5) return FramePart.Top;
            if (bottom <= 5) return FramePart.Bottom;
            return FramePart.None;
        }

        // The original edges are immutable for the duration of a drag. Rounding
        // or hitting a size limit can never accumulate an offset on the far edge.
        public static PixelRect Offset(PixelRect start, FramePart part, int dx, int dy, PixelSize min, PixelSize max)
        {
            if (part == FramePart.Move) return new PixelRect(start.X + dx, start.Y + dy, start.Width, start.Height);
            var result = start;
            if ((part & FramePart.Left) != 0)
            {
                result.Width = Math.Max(min.Width, Math.Min(max.Width, start.Width - dx));
                result.X = start.Right - result.Width;
            }
            if ((part & FramePart.Right) != 0) result.Width = Math.Max(min.Width, Math.Min(max.Width, start.Width + dx));
            if ((part & FramePart.Top) != 0)
            {
                result.Height = Math.Max(min.Height, Math.Min(max.Height, start.Height - dy));
                result.Y = start.Bottom - result.Height;
            }
            if ((part & FramePart.Bottom) != 0) result.Height = Math.Max(min.Height, Math.Min(max.Height, start.Height + dy));
            return result;
        }

        public static Cursor Shape(FramePart part)
        {
            switch (part)
            {
                case FramePart.Move: return Cursors.SizeAll;
                case FramePart.Top: case FramePart.Bottom: return Cursors.SizeNS;
                case FramePart.Left: case FramePart.Right: return Cursors.SizeWE;
                case FramePart.Top | FramePart.Left: case FramePart.Bottom | FramePart.Right: return Cursors.SizeNWSE;
                case FramePart.Top | FramePart.Right: case FramePart.Bottom | FramePart.Left: return Cursors.SizeNESW;
                default: return null;
            }
        }

        public static PixelRect Reachable(PixelRect rect, PixelRect[] areas, double scale)
        {
            int grab = (int)Math.Ceiling(98 * scale), strip = (int)Math.Ceiling(28 * scale);
            var header = new PixelRect(rect.Left, rect.Top, rect.Width, strip);
            if (areas.Length == 0 || areas.Any(a => a.Contains(header))) return rect;
            // Allow straddling monitors, but never leave just the pinned buttons visible.
            var handle = new PixelRect(header.X, header.Y, Math.Min(grab, header.Width), header.Height);
            var center = new PixelRect(header.Left + (header.Width - grab) / 2, header.Top, grab, strip);
            if (areas.Any(a => a.Contains(handle) || a.Contains(center))) return rect;
            var nearest = areas.OrderBy(a =>
            {
                double x = Math.Max(0, Math.Max(a.Left - handle.Left, handle.Right - a.Right));
                double y = Math.Max(0, Math.Max(a.Top - handle.Top, handle.Bottom - a.Bottom));
                return x * x + y * y;
            }).First();
            rect.X = Math.Max(nearest.Left, Math.Min(nearest.Right - grab, rect.X));
            rect.Y = Math.Max(nearest.Top, Math.Min(nearest.Bottom - strip, rect.Y));
            return rect;
        }
    }

    public sealed partial class NoteWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PixelPoint point);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        const uint NoZOrder = 0x0004, NoActivate = 0x0010, NoOwnerZOrder = 0x0200, NoSize = 0x0001;
        FramePart gesture;
        CaptionPress captionPress;
        PixelPoint origin;
        PixelRect startBounds, lastBounds;
        PixelSize minimum, maximum;
        IntPtr frameHandle;
        double frameScale = 1;
        bool adjusting;

        void AttachFrame()
        {
            SourceInitialized += delegate
            {
                frameHandle = new WindowInteropHelper(this).Handle;
                var source = HwndSource.FromHwnd(frameHandle);
                frameScale = source.CompositionTarget.TransformToDevice.M11;
            };
            PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var edge = EdgeAt(e.GetPosition(this), e.OriginalSource as DependencyObject);
                if (edge != FramePart.None) BeginGesture(edge, e);
            };
            PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (gesture == FramePart.None) return;
                if (e.LeftButton == MouseButtonState.Pressed) FollowPointer();
                else EndGesture(false);
                e.Handled = true;
            };
            PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (gesture == FramePart.None) return;
                FollowPointer(); EndGesture(false, true); e.Handled = true;
            };
            // Header and footer set their own cursor. The outer resize band
            // still needs precedence when the query was already handled below.
            AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler(delegate(object sender, QueryCursorEventArgs e)
            {
                var part = gesture != FramePart.None ? gesture : EdgeAt(Mouse.GetPosition(this), e.OriginalSource as DependencyObject);
                if (part == FramePart.None) return;
                e.Cursor = captionPress.Pending ? Cursors.Hand : FrameMath.Shape(part); e.Handled = true;
            }), true);
            LostMouseCapture += delegate { if (!IsMouseCaptured) EndGesture(false); };
            Deactivated += delegate { EndGesture(false); };
            IsVisibleChanged += delegate { if (!IsVisible) EndGesture(false); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (gesture != FramePart.None && e.Key == Key.Escape) { EndGesture(true); e.Handled = true; }
            };
        }

        static bool Interactive(DependencyObject item)
        {
            while (item != null)
            {
                if (item is ButtonBase || item is TextBoxBase || item is Thumb || item is ScrollBar) return true;
                item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item);
            }
            return false;
        }

        FramePart EdgeAt(Point p, DependencyObject target)
        {
            if (WindowState != WindowState.Normal || overlay.Visibility == Visibility.Visible ||
                (Mouse.Captured != null && Mouse.Captured != this)) return FramePart.None;
            var part = FrameMath.Hit(p.X, p.Y, ActualWidth, ActualHeight);
            if (part != FramePart.None && Interactive(target)) return FramePart.None;
            return part;
        }

        void EnableMove(FrameworkElement handle)
        {
            handle.Cursor = Cursors.SizeAll;
            handle.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!e.Handled && !Interactive(e.OriginalSource as DependencyObject)) BeginGesture(FramePart.Move, e);
            };
        }

        bool ReadFrame(out PixelRect rect)
        {
            NativeRect bounds;
            rect = PixelRect.Empty;
            if (frameHandle == IntPtr.Zero || !GetWindowRect(frameHandle, out bounds)) return false;
            rect = PixelRect.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            return rect.Width > 0 && rect.Height > 0;
        }

        void BeginGesture(FramePart part, MouseButtonEventArgs e, bool caption = false)
        {
            if (gesture != FramePart.None || Mouse.Captured != null || !IsVisible ||
                e.LeftButton != MouseButtonState.Pressed || WindowState != WindowState.Normal ||
                !ReadFrame(out startBounds)) return;
            Point pressed = PointToScreen(e.GetPosition(this));
            origin = new PixelPoint((int)Math.Round(pressed.X), (int)Math.Round(pressed.Y));
            minimum = new PixelSize((int)Math.Ceiling(MinWidth * frameScale), (int)Math.Ceiling(MinHeight * frameScale));
            maximum = new PixelSize((int)Math.Floor(MaxWidth * frameScale), (int)Math.Floor(MaxHeight * frameScale));
            lastBounds = startBounds;
            if (!Mouse.Capture(this, CaptureMode.Element)) return;
            if (caption) captionPress.Begin();
            gesture = part; e.Handled = true; Mouse.UpdateCursor();
        }

        void FollowPointer()
        {
            PixelPoint now;
            if (adjusting || !GetCursorPos(out now)) return;
            int dx = now.X - origin.X, dy = now.Y - origin.Y;
            if (captionPress.Pending)
            {
                if (captionPress.Wait(dx, dy, frameScale)) return;
                Mouse.UpdateCursor();
            }
            var bounds = FrameMath.Offset(startBounds, gesture, dx, dy, minimum, maximum);
            if (lastBounds != bounds && ApplyFrame(bounds, gesture == FramePart.Move)) lastBounds = bounds;
        }

        bool ApplyFrame(PixelRect bounds, bool moveOnly)
        {
            adjusting = true;
            try
            {
                return SetWindowPos(frameHandle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    NoZOrder | NoActivate | NoOwnerZOrder | (moveOnly ? NoSize : 0));
            }
            finally { adjusting = false; }
        }

        void KeepReachable()
        {
            PixelRect bounds;
            if (WindowState != WindowState.Normal || !ReadFrame(out bounds)) return;
            var safe = FrameMath.Reachable(bounds, Screen.AllScreens.Select(s => s.WorkingArea).ToArray(), frameScale);
            if (safe != bounds) ApplyFrame(safe, true);
        }

        void EndGesture(bool cancel, bool released = false)
        {
            if (gesture == FramePart.None) return;
            bool pending = captionPress.Pending;
            bool rename = captionPress.Finish(released && !cancel);
            if (!pending)
            {
                if (cancel) ApplyFrame(startBounds, false);
                else if (gesture == FramePart.Move) KeepReachable();
            }
            gesture = FramePart.None;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!pending) SaveGeometry();
            Mouse.UpdateCursor();
            if (rename && IsVisible && IsActive && overlay.Visibility != Visibility.Visible) Rename();
        }

        void SaveGeometry()
        {
            PixelRect bounds;
            if (!positioned || adjusting || gesture != FramePart.None || WindowState != WindowState.Normal || !ReadFrame(out bounds)) return;
            double x = bounds.X / frameScale, y = bounds.Y / frameScale;
            double w = bounds.Width / frameScale, h = bounds.Height / frameScale;
            if (Note.Left == x && Note.Top == y && Note.Width == w && Note.Height == h) return;
            Note.Left = x; Note.Top = y; Note.Width = w; Note.Height = h;
            controller.Changed();
        }
    }
}
