using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoursePilot
{
    internal sealed class EditorScrollMetrics
    {
        private const int WindowStyle = -16, HorizontalScrollStyle = 0x00100000, VerticalScrollStyle = 0x00200000;
        private const int HorizontalScroll = 0x0114, VerticalScroll = 0x0115, ThumbPosition = 4;
        private const int EmSetScrollPos = 0x04de;
        private const int EmFirstVisibleLine = 0x00ce, EmLineIndex = 0x00bb, EmPosFromChar = 0x00d6;
        private const int VerticalObjectId = -5, HorizontalObjectId = -6, StateInvisible = 0x8000;
        private const int RangePagePosition = 7;
        private static readonly int ScrollInfoSize = Marshal.SizeOf(typeof(ScrollInfo));
        private static readonly int BarInfoSize = Marshal.SizeOf(typeof(ScrollBarInfo));
        private readonly RichTextBox box;
        private readonly bool native;
        private readonly ScrollBar monoHorizontal, monoVertical;

        public EditorScrollMetrics(RichTextBox box)
        {
            this.box = box;
            native = Environment.OSVersion.Platform == PlatformID.Win32NT;
            if (!native)
            {
                // Mono's X11 implementation owns two implicit children. Its public
                // Controls collection deliberately omits them, but exposes them to UIA.
                monoHorizontal = MonoBar(box, "UIAHScrollBar");
                monoVertical = MonoBar(box, "UIAVScrollBar");
            }
        }

        private static ScrollBar MonoBar(RichTextBox box, string property)
        {
            PropertyInfo accessor = typeof(TextBoxBase).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic);
            return accessor == null ? null : accessor.GetValue(box, null) as ScrollBar;
        }

        internal static int FirstVisibleLine(RichTextBox box)
        {
            if (!box.IsHandleCreated || box.IsDisposed) return 0;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                return Math.Max(0, SendMessage(box.Handle, EmFirstVisibleLine, IntPtr.Zero, IntPtr.Zero).ToInt32());
            return box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
        }

        internal static int LineTop(RichTextBox box, int lineNumber)
        {
            if (!box.IsHandleCreated || box.IsDisposed || lineNumber < 0) return Int32.MaxValue;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                int offset = box.GetFirstCharIndexFromLine(lineNumber);
                return offset < 0 ? Int32.MaxValue : box.GetPositionFromCharIndex(offset).Y;
            }
            IntPtr index = SendMessage(box.Handle, EmLineIndex, new IntPtr(lineNumber), IntPtr.Zero);
            if (index.ToInt32() < 0) return Int32.MaxValue;
            // Use RichEdit's POINTL output, rather than the packed 16-bit coordinates
            // supplied by the older plain-edit-control message of the same name.
            var point = new Point(0, Int32.MinValue);
            GetCharPoint(box.Handle, EmPosFromChar, ref point, index);
            return point.Y == Int32.MinValue ? box.GetPositionFromCharIndex(index.ToInt32()).Y : point.Y;
        }

        // The range exposed to the thumb starts at zero and ends at the last reachable
        // position. The Win32 and Forms Maximum values themselves include the page.
        public bool Read(bool vertical, out int position, out int maximum, out int page)
        {
            position = maximum = 0; page = 1;
            if (!box.IsHandleCreated || box.IsDisposed || !box.Visible) return false;
            if (!native)
            {
                ScrollBar bar = vertical ? monoVertical : monoHorizontal;
                if (bar == null || !bar.Visible || !bar.Enabled) return false;
                page = Math.Max(1, bar.LargeChange);
                maximum = Math.Max(0, bar.Maximum - bar.Minimum - page + 1);
                position = Math.Max(0, Math.Min(maximum, bar.Value - bar.Minimum));
                return true;
            }
            int style = GetWindowLong(box.Handle, WindowStyle);
            if ((style & (vertical ? VerticalScrollStyle : HorizontalScrollStyle)) == 0) return false;
            ScrollInfo info;
            if (!NativeInfo(vertical, out info)) return false;
            page = Math.Max(1, info.Page);
            maximum = Math.Max(0, info.Maximum - info.Minimum - page + 1);
            position = Math.Max(0, Math.Min(maximum, info.Position - info.Minimum));
            return true;
        }

        public bool Move(bool vertical, int target)
        {
            int current, maximum, page;
            if (!Read(vertical, out current, out maximum, out page)) return false;
            int next = Math.Max(0, Math.Min(target, maximum));
            if (next == current && (!native || next != maximum || maximum == 0)) return true;
            if (!native)
            {
                ScrollBar bar = vertical ? monoVertical : monoHorizontal;
                bar.Value = bar.Minimum + next;
                return true;
            }
            ScrollInfo info;
            if (!NativeInfo(vertical, out info)) return false;
            if (info.Maximum <= UInt16.MaxValue && info.Minimum >= 0)
            {
                // RichEdit scales very tall documents into its native thumb range.
                // Use that very same coordinate system; never truncate a pixel offset.
                int thumb = next == maximum ? info.Maximum : info.Minimum + next;
                SendMessage(box.Handle, vertical ? VerticalScroll : HorizontalScroll, new IntPtr((thumb << 16) | ThumbPosition), IntPtr.Zero);
            }
            else
            {
                // Controls publishing a full-width scroll range accept pixel offsets
                // through EM_SETSCROLLPOS. Preserve the position on the other axis.
                ScrollInfo other;
                int unchanged = NativeInfo(!vertical, out other) ? other.Position : 0;
                var point = new Point(vertical ? unchanged : info.Minimum + next,
                                      vertical ? info.Minimum + next : unchanged);
                SetScrollPoint(box.Handle, EmSetScrollPos, IntPtr.Zero, ref point);
            }
            return true;
        }

        // Coordinates are relative to the outer top-left of box, including its border.
        public bool Bounds(bool vertical, out Rectangle rect)
        {
            rect = Rectangle.Empty;
            if (!box.IsHandleCreated || box.IsDisposed || !box.Visible) return false;
            if (!native)
            {
                ScrollBar bar = vertical ? monoVertical : monoHorizontal;
                if (bar == null || !bar.Visible || !bar.Enabled || box.Parent == null) return false;
                rect = box.Parent.RectangleToClient(box.RectangleToScreen(bar.Bounds));
                rect.Offset(-box.Left, -box.Top);
                return rect.Width > 0 && rect.Height > 0;
            }
            var data = new ScrollBarInfo { Size = BarInfoSize };
            NativeRect outer;
            if (!GetScrollBarInfo(box.Handle, vertical ? VerticalObjectId : HorizontalObjectId, ref data) || (data.State & StateInvisible) != 0 ||
                !GetWindowRect(box.Handle, out outer)) return false;
            rect = Rectangle.FromLTRB(data.Rect.Left - outer.Left, data.Rect.Top - outer.Top,
                                      data.Rect.Right - outer.Left, data.Rect.Bottom - outer.Top);
            return rect.Width > 0 && rect.Height > 0;
        }

        private bool NativeInfo(bool vertical, out ScrollInfo info)
        {
            info = new ScrollInfo { Size = ScrollInfoSize, Mask = RangePagePosition };
            return GetScrollInfo(box.Handle, vertical ? 1 : 0, ref info);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScrollInfo { public int Size, Mask, Minimum, Maximum, Page, Position, TrackPosition; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct ScrollBarInfo
        {
            public int Size;
            public NativeRect Rect;
            public int LineButton, ThumbTop, ThumbBottom, Reserved, State;
            public int DecreaseArrow, PageBefore, Thumb, PageAfter, IncreaseArrow;
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr window, int axis, ref ScrollInfo info);
        [DllImport("user32.dll")]
        private static extern bool GetScrollBarInfo(IntPtr window, int objectId, ref ScrollBarInfo info);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SetScrollPoint(IntPtr window, int msg, IntPtr wparam, ref Point point);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr GetCharPoint(IntPtr window, int msg, ref Point point, IntPtr lparam);
    }
}
