using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace UsageWidget
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowPos { public IntPtr Window, After; public int X, Y, Width, Height, Flags; }

        public const int NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10;
        public const int ToolWindow = 0x80, NoActivateStyle = 0x08000000;
        public static readonly IntPtr Bottom = new IntPtr(1), TopMost = new IntPtr(-1), NotTopMost = new IntPtr(-2);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr window, int relation);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr window, int index, int value);

        public static void AddExStyle(IntPtr window, int style)
        {
            SetWindowLong(window, -20, GetWindowLong(window, -20) | style);
        }

        public static bool IsTopMost(IntPtr window) { return (GetWindowLong(window, -20) & 8) != 0; }

        public static bool IsAbove(IntPtr upper, IntPtr lower)
        {
            for (IntPtr w = GetWindow(lower, 3); w != IntPtr.Zero; w = GetWindow(w, 3))
                if (w == upper) return true;
            return false;
        }

        /// <summary>이 창보다 위에 있는 바탕화면 창. 없으면 0. '바탕 화면 보기' 상태에서 생긴다.</summary>
        public static IntPtr DesktopAbove(IntPtr window)
        {
            StringBuilder name = new StringBuilder(64);
            for (IntPtr w = GetWindow(window, 3); w != IntPtr.Zero; w = GetWindow(w, 3))
            {
                if (!IsWindowVisible(w)) continue;
                GetClassName(w, name, name.Capacity);
                string text = name.ToString();
                if (text == "Progman" || text == "WorkerW") return w;
            }
            return IntPtr.Zero;
        }

        /// <summary>바로 위에 있는 창.</summary>
        public static IntPtr Previous(IntPtr window) { return GetWindow(window, 3); }
    }

    /// <summary>
    /// 창을 바탕화면 바로 위, 다른 모든 프로그램 아래에 붙여 둔다.
    /// '바탕 화면 보기'(Win+D)는 바탕화면을 다른 창 위로 끌어올리므로, 그동안은 끌어올려진 바탕화면 바로 위로 옮긴다.
    /// </summary>
    class DesktopLayer
    {
        const int WindowPosChanging = 0x46;

        readonly IntPtr window;
        // 바탕화면이 올라왔는지 재는 기준점. 보이지 않고 항상 맨 아래에 머문다.
        readonly HwndSource probe;
        bool raised, moving;
        DateTime settleUntilUtc;

        public DesktopLayer(Window target)
        {
            window = new WindowInteropHelper(target).Handle;
            Native.AddExStyle(window, Native.ToolWindow); // Alt+Tab 목록에서 뺀다
            HwndSource.FromHwnd(window).AddHook(KeepAtBottom);

            HwndSourceParameters parameters = new HwndSourceParameters("UsageWidgetProbe", 0, 0);
            parameters.WindowStyle = unchecked((int)0x80000000);
            parameters.ExtendedWindowStyle = Native.ToolWindow;
            probe = new HwndSource(parameters);
            SetOrder(probe.Handle, Native.Bottom);
            Move(Native.Bottom);

            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += delegate { Update(); };
            timer.Start();
            target.Closed += delegate { timer.Stop(); probe.Dispose(); };
        }

        void Update()
        {
            bool shown = Native.DesktopAbove(probe.Handle) != IntPtr.Zero;
            // 탐색기가 화면을 바꾸는 중에 위젯을 다시 내려 버릴 수 있다. 그래서 바뀐 순간에 한 번만 옮기지 않고,
            // 올라가 있는 동안은 실제 순서를 매번 확인하고, 내려올 때는 화면이 자리 잡을 때까지 되풀이한다.
            if (raised && !shown) settleUntilUtc = DateTime.UtcNow.AddSeconds(2);
            raised = shown;
            if (shown)
            {
                IntPtr desktop = Native.DesktopAbove(window);
                if (desktop != IntPtr.Zero) MoveAbove(desktop);
            }
            else if (DateTime.UtcNow < settleUntilUtc) Move(Native.Bottom);
        }

        /// <summary>바탕화면 바로 위에 끼워 넣는다. 그 위에 이미 열린 프로그램보다는 아래에 있게 된다.</summary>
        void MoveAbove(IntPtr desktop)
        {
            IntPtr previous = Native.Previous(desktop);
            if (previous != IntPtr.Zero && !Native.IsTopMost(previous))
            {
                Move(previous);
                return;
            }
            // 바탕화면 위에 '항상 위' 창만 있으면, 올렸다가 풀어서 일반 창 가운데 맨 위로 보낸다.
            Move(Native.TopMost);
            Move(Native.NotTopMost);
        }

        void Move(IntPtr after)
        {
            moving = true;
            SetOrder(window, after);
            moving = false;
        }

        static void SetOrder(IntPtr target, IntPtr after)
        {
            Native.SetWindowPos(target, after, 0, 0, 0, 0, Native.NoSize | Native.NoMove | Native.NoActivate);
        }

        /// <summary>클릭하거나 활성화해도 앞으로 나오지 않게 한다.</summary>
        IntPtr KeepAtBottom(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WindowPosChanging || moving) return IntPtr.Zero;
            Native.WindowPos pos = (Native.WindowPos)Marshal.PtrToStructure(lParam, typeof(Native.WindowPos));
            if ((pos.Flags & Native.NoZOrder) != 0) return IntPtr.Zero;
            if (raised) pos.Flags |= Native.NoZOrder; // 바탕화면 바로 위 자리를 지킨다
            else pos.After = Native.Bottom;
            Marshal.StructureToPtr(pos, lParam, false);
            return IntPtr.Zero;
        }
    }
}
