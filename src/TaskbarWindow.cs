using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace UsageWidget
{
    /// <summary>
    /// 작업 표시줄의 알림 영역 바로 왼쪽에 붙는 작은 표시. 서비스마다 마크와 한도별 막대를 보여준다.
    /// 한 구역에 세로로 세 개까지 놓고, 넘치면 먼저 선택한 구역이 왼쪽으로 밀리고 오른쪽에 새 구역이 생긴다.
    /// </summary>
    class TaskbarWindow : Window
    {
        const int RowsPerColumn = 3;
        const double BarWidth = 52;

        readonly StackPanel columns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly IntPtr taskbar;
        IntPtr handle;
        string shown;

        static IntPtr FindTaskbar() { return Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); }

        public static bool Available { get { return FindTaskbar() != IntPtr.Zero; } }

        public TaskbarWindow()
        {
            Title = "남은 사용 한도 (작업 표시줄)";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            // 완전히 투명하면 마우스가 통과해서 설명과 메뉴가 나오지 않는다.
            Background = new SolidColorBrush(Color.FromArgb(1, 128, 128, 128));
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.Width;
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            UseLayoutRounding = true;
            Height = 48;
            Left = Top = -10000; // 위치를 잡기 전까지 보이지 않게 한다
            Content = columns;

            // 작업 표시줄이 소유한 창은 항상 그 위에 있고, 전체 화면 때 작업 표시줄과 함께 내려간다.
            taskbar = FindTaskbar();
            new WindowInteropHelper(this).Owner = taskbar;

            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += delegate { Place(); };
            SourceInitialized += delegate
            {
                handle = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(handle, Native.ToolWindow | Native.NoActivateStyle);
                timer.Start();
            };
            SizeChanged += delegate { Place(); };
            Closed += delegate { timer.Stop(); };
        }

        /// <summary>선택한 순서대로 다시 그린다.</summary>
        public void Show(IList<ServicePanel> services)
        {
            // 같은 내용이면 그대로 둔다. 다시 그리면 열려 있던 설명이 닫힌다.
            string next = string.Join("|", services.Select(Describe));
            if (next == shown) return;
            shown = next;

            columns.Children.Clear();
            for (int start = 0; start < services.Count; start += RowsPerColumn)
            {
                StackPanel column = new StackPanel { Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                foreach (ServicePanel service in services.Skip(start).Take(RowsPerColumn)) column.Children.Add(Row(service));
                columns.Children.Add(column);
            }
        }

        static UIElement Row(ServicePanel service)
        {
            Image mark = Ui.Mark(service.Source.Id, Theme.Taskbar.Dark);
            mark.Width = mark.Height = 12;
            mark.Margin = new Thickness(0, 0, 5, 0);

            StackPanel bars = new StackPanel { Width = BarWidth, VerticalAlignment = VerticalAlignment.Center };
            List<LimitWindow> limits = service.Limits;
            foreach (LimitWindow limit in limits) bars.Children.Add(Bar(limit.RemainingPercent()));
            if (limits.Count == 0) bars.Children.Add(Bar(0));

            StackPanel row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = 14,
                Background = Brushes.Transparent,
                ToolTip = Describe(service)
            };
            System.Windows.Automation.AutomationProperties.SetName(row, (string)row.ToolTip);
            row.Children.Add(mark);
            row.Children.Add(bars);
            return row;
        }

        static Border Bar(int remaining)
        {
            return new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = Theme.Taskbar.Track,
                Margin = new Thickness(0, 1, 0, 1),
                Child = new Border
                {
                    CornerRadius = new CornerRadius(1.5),
                    Background = Theme.Taskbar.ForRemaining(remaining),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = BarWidth * remaining / 100
                }
            };
        }

        static string Describe(ServicePanel service)
        {
            string name = service.Source.Name;
            List<LimitWindow> limits = service.Limits;
            if (limits.Count == 0)
                return name + "\n" + (service.PendingAction == null ? "아직 한도를 받지 못했습니다"
                    : "오른쪽 클릭 후 '" + service.PendingAction + "'을 눌러 주세요");
            return name + "\n" + string.Join("\n", limits.Select(w =>
                w.Label() + " " + w.RemainingPercent() + "% 남음 · " + Ui.ResetText(w.ResetsAtUtc)));
        }

        /// <summary>알림 영역 왼쪽에 맞춘다. 알림 영역 너비는 아이콘이 늘고 줄 때마다 바뀐다.</summary>
        void Place()
        {
            if (handle == IntPtr.Zero) return;
            IntPtr tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.Rect bar, area;
            if (tray == IntPtr.Zero || !Native.GetWindowRect(taskbar, out bar) || !Native.GetWindowRect(tray, out area)) return;

            // 전체 화면 프로그램이 뜨면 작업 표시줄은 뒤로 물러난다. 그때는 같이 물러나고, 평소에는 바로 위에 둔다.
            bool front = Native.IsTopMost(taskbar);
            if (front != Native.IsTopMost(handle) || (front && Native.IsAbove(taskbar, handle)))
                Native.SetWindowPos(handle, front ? Native.TopMost : Native.NotTopMost, 0, 0, 0, 0,
                    Native.NoSize | Native.NoMove | Native.NoActivate);

            PresentationSource source = PresentationSource.FromVisual(this);
            if (source == null) return;
            double scale = source.CompositionTarget.TransformToDevice.M11;
            Height = (bar.Bottom - bar.Top) / scale;
            Native.SetWindowPos(handle, IntPtr.Zero, area.Left - (int)Math.Ceiling(ActualWidth * scale), bar.Top, 0, 0,
                Native.NoSize | Native.NoZOrder | Native.NoActivate);
        }
    }
}
