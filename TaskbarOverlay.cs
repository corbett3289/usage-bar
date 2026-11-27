using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace UsageBar
{
    internal sealed class TaskbarOverlay : Form
    {
        private const int CardWidth = 172;
        private const int CardHeight = 39;
        private const int AnchorRefreshMs = 600;
        private const int AnchorExpiryMs = 1800;
        private const string NoValue = "\u2014";

        private readonly Timer placementTimer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Task<TaskbarAnchors> anchorQuery;
        private TaskbarAnchors anchors;
        private long lastQueryStarted = -AnchorRefreshMs;
        private long anchorSampleTime;
        private Rectangle paintedBounds;
        private bool needsPaint = true;
        private bool overlayEnabled = true;
        private string codex5h = NoValue;
        private string codex7d = NoValue;
        private string claude5h = NoValue;
        private string claude7d = NoValue;

        public TaskbarOverlay()
        {
            AccessibleName = "AI usage allotments";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;

            placementTimer = new Timer { Interval = 250 };
            placementTimer.Tick += UpdatePlacement;
            placementTimer.Start();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                const int WS_EX_TRANSPARENT = 0x00000020;
                const int WS_EX_TOOLWINDOW = 0x00000080;
                const int WS_EX_LAYERED = 0x00080000;
                const int WS_EX_NOACTIVATE = 0x08000000;
                parameters.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
                return parameters;
            }
        }

        public void SetRows(string codex5h, string codex7d, string claude5h, string claude7d)
        {
            codex5h = codex5h ?? NoValue;
            codex7d = codex7d ?? NoValue;
            claude5h = claude5h ?? NoValue;
            claude7d = claude7d ?? NoValue;
            if (this.codex5h == codex5h && this.codex7d == codex7d &&
                this.claude5h == claude5h && this.claude7d == claude7d)
            {
                return;
            }

            this.codex5h = codex5h;
            this.codex7d = codex7d;
            this.claude5h = claude5h;
            this.claude7d = claude7d;
            needsPaint = true;
        }

        public void SetOverlayEnabled(bool enabled)
        {
            overlayEnabled = enabled;
            if (enabled)
            {
                placementTimer.Start();
                UpdatePlacement(this, EventArgs.Empty);
            }
            else
            {
                placementTimer.Stop();
                Hide();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                placementTimer.Dispose();
            }

            base.Dispose(disposing);
        }

        private void UpdatePlacement(object sender, EventArgs args)
        {
            IntPtr taskbar = Native.FindWindow("Shell_TrayWnd", null);
            Rectangle taskbarBounds;
            Rectangle monitorBounds;
            if (!overlayEnabled || !TryGetTaskbarBounds(taskbar, out taskbarBounds, out monitorBounds) ||
                IsForegroundFullScreen(taskbar, monitorBounds))
            {
                Hide();
                return;
            }

            // UI Automation calls into Explorer. Keep that work off the UI thread and limit it to one request.
            if (anchorQuery != null && anchorQuery.IsCompleted)
            {
                anchors = anchorQuery.Exception == null && !anchorQuery.IsCanceled ? anchorQuery.Result : null;
                anchorSampleTime = lastQueryStarted;
                anchorQuery = null;
            }

            long now = clock.ElapsedMilliseconds;
            if (anchorQuery == null && now - lastQueryStarted >= AnchorRefreshMs)
            {
                lastQueryStarted = now;
                anchorQuery = Task.Run(() => ReadAnchors(taskbar));
            }

            if (anchors == null || anchors.Window != taskbar || now - anchorSampleTime > AnchorExpiryMs)
            {
                Hide();
                return;
            }

            int dpi = (int)Native.GetDpiForWindow(taskbar);
            Rectangle bounds = CalculateBounds(taskbarBounds, anchors.Widgets, anchors.Start, dpi);
            if (bounds.IsEmpty)
            {
                Hide();
                return;
            }

            if (needsPaint || paintedBounds != bounds || !Visible)
            {
                if (!PresentCard(bounds))
                {
                    Hide();
                    return;
                }

                paintedBounds = bounds;
                needsPaint = false;
            }

            if (!Visible)
            {
                Show();
            }
            KeepAboveTaskbar(taskbar);
        }

        private void KeepAboveTaskbar(IntPtr taskbar)
        {
            IntPtr overlay = Handle;
            IntPtr previous = Native.Topmost;
            bool taskbarIsAboveOverlay = false;
            Native.EnumWindows(delegate(IntPtr window, IntPtr unused)
            {
                if (window == overlay) return false;
                if (window == taskbar)
                {
                    taskbarIsAboveOverlay = true;
                    return false;
                }
                previous = window;
                return true;
            }, IntPtr.Zero);

            if (taskbarIsAboveOverlay)
            {
                // Explorer can raise the taskbar after an app switch. Stay just above it, below any higher flyouts.
                Native.SetWindowPos(overlay, previous, 0, 0, 0, 0,
                    Native.NoMove | Native.NoSize | Native.NoActivate | Native.NoOwnerZOrder);
            }
        }

        private static TaskbarAnchors ReadAnchors(IntPtr taskbar)
        {
            var root = AutomationElement.FromHandle(taskbar);
            Rectangle widgets = ReadAnchor(root, "WidgetsButton");
            Rectangle start = ReadAnchor(root, "StartButton");
            if (widgets.IsEmpty || start.IsEmpty)
            {
                return null;
            }

            return new TaskbarAnchors { Window = taskbar, Widgets = widgets, Start = start };
        }

        private static Rectangle ReadAnchor(AutomationElement root, string automationId)
        {
            var condition = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
            var element = root.FindFirst(TreeScope.Descendants, condition);
            if (element == null || element.Current.IsOffscreen)
            {
                return Rectangle.Empty;
            }

            var bounds = element.Current.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return Rectangle.Empty;
            }

            return Rectangle.FromLTRB(
                (int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top),
                (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom));
        }

        internal static Rectangle CalculateBounds(Rectangle taskbar, Rectangle widgets, Rectangle start, int dpi)
        {
            if (dpi <= 0 || taskbar.IsEmpty || widgets.IsEmpty || start.IsEmpty ||
                !taskbar.Contains(widgets) || !taskbar.Contains(start))
            {
                return Rectangle.Empty;
            }

            int padding = Scale(6, dpi);
            int width = Scale(CardWidth, dpi);
            int height = Scale(CardHeight, dpi);
            int gapLeft = widgets.Right + padding;
            int gapRight = start.Left - padding;
            if (gapRight - gapLeft < width || taskbar.Height < height + Scale(4, dpi))
            {
                return Rectangle.Empty;
            }

            int x = gapLeft + (gapRight - gapLeft - width) / 2;
            int y = taskbar.Top + (taskbar.Height - height) / 2;
            return new Rectangle(x, y, width, height);
        }

        private static int Scale(int value, int dpi)
        {
            return (value * dpi + 48) / 96;
        }

        private static bool TryGetTaskbarBounds(IntPtr window, out Rectangle bounds, out Rectangle monitorBounds)
        {
            bounds = Rectangle.Empty;
            monitorBounds = Rectangle.Empty;
            if (window == IntPtr.Zero || !Native.IsWindowVisible(window))
            {
                return false;
            }

            var appBar = new Native.AppBarData
            {
                Size = (uint)Marshal.SizeOf(typeof(Native.AppBarData)),
                Window = window
            };
            const uint getState = 4;
            const uint getTaskbarPosition = 5;
            const ulong autoHide = 1;
            if ((Native.SHAppBarMessage(getState, ref appBar).ToUInt64() & autoHide) != 0 ||
                Native.SHAppBarMessage(getTaskbarPosition, ref appBar) == UIntPtr.Zero)
            {
                return false;
            }

            var monitor = Native.MonitorFromWindow(window, 0);
            var monitorInfo = new Native.MonitorInfo { Size = (uint)Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            Native.Rect actualWindow;
            if (monitor == IntPtr.Zero || !Native.GetMonitorInfo(monitor, ref monitorInfo) ||
                !Native.GetWindowRect(window, out actualWindow))
            {
                return false;
            }

            monitorBounds = monitorInfo.Monitor.ToRectangle();
            bounds = appBar.Bounds.ToRectangle();
            return bounds == actualWindow.ToRectangle() && bounds.Bottom == monitorBounds.Bottom &&
                monitorBounds.Contains(bounds) && bounds.Width > bounds.Height;
        }

        private static bool IsForegroundFullScreen(IntPtr taskbar, Rectangle monitor)
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == taskbar || foreground == Native.GetShellWindow() ||
                !Native.IsWindowVisible(foreground) || Native.IsIconic(foreground))
            {
                return false;
            }

            Native.Rect rect;
            const int extendedFrameBounds = 9;
            if (Native.DwmGetWindowAttribute(foreground, extendedFrameBounds, out rect, Marshal.SizeOf(typeof(Native.Rect))) != 0 &&
                !Native.GetWindowRect(foreground, out rect))
            {
                return false;
            }

            return rect.Left <= monitor.Left + 1 && rect.Right >= monitor.Right - 1 &&
                rect.Top <= monitor.Top + 1 && rect.Bottom >= monitor.Bottom - 1;
        }

        private bool PresentCard(Rectangle bounds)
        {
            IntPtr sourceContext = Native.CreateCompatibleDC(IntPtr.Zero);
            if (sourceContext == IntPtr.Zero)
            {
                return false;
            }

            IntPtr bitmap = IntPtr.Zero;
            IntPtr original = IntPtr.Zero;
            try
            {
                var info = new Native.BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf(typeof(Native.BitmapInfoHeader)),
                    Width = bounds.Width,
                    Height = -bounds.Height,
                    Planes = 1,
                    BitCount = 32
                };
                IntPtr bits;
                bitmap = Native.CreateDIBSection(sourceContext, ref info, 0, out bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                {
                    return false;
                }

                original = Native.SelectObject(sourceContext, bitmap);
                if (original == IntPtr.Zero || original == new IntPtr(-1))
                {
                    return false;
                }

                using (var surface = new Bitmap(bounds.Width, bounds.Height, bounds.Width * 4, PixelFormat.Format32bppPArgb, bits))
                using (var graphics = Graphics.FromImage(surface))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.ScaleTransform((float)bounds.Width / CardWidth, (float)bounds.Height / CardHeight);
                    DrawCard(graphics);
                }

                var destination = new Native.Point { X = bounds.Left, Y = bounds.Top };
                var size = new Native.Size { Width = bounds.Width, Height = bounds.Height };
                var source = new Native.Point();
                const byte sourceAlpha = 1;
                const uint layeredAlpha = 2;
                var blend = new Native.BlendFunction { SourceConstantAlpha = 255, AlphaFormat = sourceAlpha };
                return Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref size,
                    sourceContext, ref source, 0, ref blend, layeredAlpha);
            }
            finally
            {
                if (original != IntPtr.Zero && original != new IntPtr(-1))
                {
                    Native.SelectObject(sourceContext, original);
                }

                if (bitmap != IntPtr.Zero)
                {
                    Native.DeleteObject(bitmap);
                }

                Native.DeleteDC(sourceContext);
            }
        }

        private void DrawCard(Graphics graphics)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (var outline = new GraphicsPath())
            using (var background = new SolidBrush(Color.FromArgb(242, 31, 34, 41)))
            using (var border = new Pen(Color.FromArgb(240, 69, 74, 85)))
            using (var divider = new Pen(Color.FromArgb(80, 92, 98, 112)))
            using (var foreground = new SolidBrush(Color.FromArgb(246, 247, 251)))
            using (var muted = new SolidBrush(Color.FromArgb(185, 192, 204)))
            using (var codexColor = new SolidBrush(Color.FromArgb(174, 162, 250)))
            using (var claudeColor = new SolidBrush(Color.FromArgb(244, 166, 121)))
            using (var labelFont = new Font("Segoe UI Semibold", 10, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var valueFont = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var windowFont = new Font("Segoe UI", 8, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var text = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            {
                outline.AddArc(0.6f, 0.6f, 15, 15, 180, 90);
                outline.AddArc(CardWidth - 15.6f, 0.6f, 15, 15, 270, 90);
                outline.AddArc(CardWidth - 15.6f, CardHeight - 15.6f, 15, 15, 0, 90);
                outline.AddArc(0.6f, CardHeight - 15.6f, 15, 15, 90, 90);
                outline.CloseFigure();

                graphics.FillPath(background, outline);
                graphics.DrawPath(border, outline);
                graphics.DrawLine(divider, 10, 19.5f, CardWidth - 10, 19.5f);

                graphics.FillEllipse(codexColor, 9, 8, 4.5f, 4.5f);
                graphics.FillEllipse(claudeColor, 9, 26, 4.5f, 4.5f);
                graphics.DrawString("Codex", labelFont, foreground, new RectangleF(17, 2, 44, 16), text);
                graphics.DrawString("Claude", labelFont, foreground, new RectangleF(17, 20, 44, 16), text);

                graphics.DrawString("5h", windowFont, muted, new RectangleF(62, 3, 15, 16), text);
                graphics.DrawString("5h", windowFont, muted, new RectangleF(62, 21, 15, 16), text);
                graphics.DrawString("7d", windowFont, muted, new RectangleF(114, 3, 15, 16), text);
                graphics.DrawString("7d", windowFont, muted, new RectangleF(114, 21, 15, 16), text);
                graphics.DrawString(codex5h, valueFont, foreground, new RectangleF(77, 2, 35, 16), text);
                graphics.DrawString(claude5h, valueFont, foreground, new RectangleF(77, 20, 35, 16), text);
                graphics.DrawString(codex7d, valueFont, foreground, new RectangleF(129, 2, 35, 16), text);
                graphics.DrawString(claude7d, valueFont, foreground, new RectangleF(129, 20, 35, 16), text);
            }
        }

        private sealed class TaskbarAnchors
        {
            public IntPtr Window;
            public Rectangle Widgets;
            public Rectangle Start;
        }

        private static class Native
        {
            internal static readonly IntPtr Topmost = new IntPtr(-1);
            internal const uint NoSize = 0x0001;
            internal const uint NoMove = 0x0002;
            internal const uint NoActivate = 0x0010;
            internal const uint NoOwnerZOrder = 0x0200;

            [return: MarshalAs(UnmanagedType.Bool)]
            internal delegate bool EnumWindow(IntPtr window, IntPtr parameter);

            [StructLayout(LayoutKind.Sequential)]
            internal struct Rect
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;

                public Rectangle ToRectangle()
                {
                    return Rectangle.FromLTRB(Left, Top, Right, Bottom);
                }
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct AppBarData
            {
                public uint Size;
                public IntPtr Window;
                public uint CallbackMessage;
                public uint Edge;
                public Rect Bounds;
                public IntPtr Parameter;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct MonitorInfo
            {
                public uint Size;
                public Rect Monitor;
                public Rect WorkArea;
                public uint Flags;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct BitmapInfoHeader
            {
                public uint Size;
                public int Width;
                public int Height;
                public ushort Planes;
                public ushort BitCount;
                public uint Compression;
                public uint ImageSize;
                public int XPixelsPerMeter;
                public int YPixelsPerMeter;
                public uint ColorsUsed;
                public uint ImportantColors;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Point
            {
                public int X;
                public int Y;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Size
            {
                public int Width;
                public int Height;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct BlendFunction
            {
                public byte BlendOp;
                public byte BlendFlags;
                public byte SourceConstantAlpha;
                public byte AlphaFormat;
            }

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            internal static extern IntPtr FindWindow(string className, string name);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

            [DllImport("shell32.dll")]
            internal static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

            [DllImport("user32.dll")]
            internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool IsWindowVisible(IntPtr window);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool IsIconic(IntPtr window);

            [DllImport("user32.dll")]
            internal static extern IntPtr GetForegroundWindow();

            [DllImport("user32.dll")]
            internal static extern IntPtr GetShellWindow();

            [DllImport("user32.dll")]
            internal static extern uint GetDpiForWindow(IntPtr window);

            [DllImport("dwmapi.dll")]
            internal static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect rect, int size);

            [DllImport("gdi32.dll")]
            internal static extern IntPtr CreateCompatibleDC(IntPtr deviceContext);

            [DllImport("gdi32.dll")]
            internal static extern IntPtr CreateDIBSection(IntPtr deviceContext, ref BitmapInfoHeader info, uint usage,
                out IntPtr bits, IntPtr section, uint offset);

            [DllImport("gdi32.dll")]
            internal static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr item);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool DeleteObject(IntPtr item);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool DeleteDC(IntPtr deviceContext);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool UpdateLayeredWindow(IntPtr window, IntPtr target, ref Point destination,
                ref Size size, IntPtr source, ref Point sourceStart, uint colorKey, ref BlendFunction blend, uint flags);
        }
    }
}
