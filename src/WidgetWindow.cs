using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace UsageWidget
{
    class WidgetWindow : Window
    {
        readonly List<ServicePanel> panels = new List<ServicePanel>();
        // 한 번이라도 쓴 패널. 화면에 올리지 않은 서비스도 로그인 상태를 물을 때 쓴다.
        readonly Dictionary<string, ServicePanel> known = new Dictionary<string, ServicePanel>();
        readonly StackPanel list = new StackPanel();
        readonly Border card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = Theme.App.Card,
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.22, Direction = 270 }
        };
        readonly Border outline = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderBrush = Theme.App.Edge,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 13)
        };
        readonly TextBlock title = Ui.Text("남은 한도", 11, Theme.App.Muted, FontWeights.Normal);
        readonly DispatcherTimer moveTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        bool movable;
        TaskbarWindow taskbar;
        DesktopLayer layer;
        // 바탕화면 표시를 꺼 두었는데 작업 표시줄에서 더블클릭해 잠시 꺼내 보는 중
        bool peeking;
        readonly TextBlock updated = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);
        static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(6);

        readonly ContextMenu menu;
        readonly object pendingTag = new object();
        MenuItem transparency;
        readonly MenuItem update = new MenuItem();
        DateTime lastUpdateCheckUtc;
        bool updating;
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();

        public WidgetWindow()
        {
            Title = "남은 사용 한도";
            Icon = Ui.AppIcon(32);
            ShowInTaskbar = false; // 작업 표시줄에는 TaskbarWindow가 대신 나온다
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            SizeToContent = SizeToContent.Height;
            Width = 286;
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            UseLayoutRounding = true;
            ApplyTransparency();

            DockPanel header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            Button gear = Ui.IconButton("\uE713", "설정");
            gear.Click += delegate { OpenMenu(gear); };
            DockPanel.SetDock(gear, Dock.Right);
            header.Children.Add(gear);
            DockPanel.SetDock(updated, Dock.Right);
            header.Children.Add(updated);
            Image icon = new Image { Source = Ui.AppIcon(16), Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0) };
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);
            header.Children.Add(title);

            StackPanel content = new StackPanel();
            content.Children.Add(header);
            content.Children.Add(list);

            Grid root = new Grid { Margin = new Thickness(10) };
            // 배경과 그림자는 별도 레이어에 둔다. 글자는 그대로 두고 배경만 투명하게 만들 수 있다.
            root.Children.Add(card);
            outline.Child = content;
            root.Children.Add(outline);
            Content = root;
            menu = BuildMenu();
            BuildTray();
            ShowServices();

            MouseLeftButtonDown += OnPress;
            moveTimeout.Tick += delegate { SetMovable(false); };
            SourceInitialized += delegate
            {
                layer = new DesktopLayer(this);
                layer.FrontEnded += delegate
                {
                    peeking = false;
                    ApplyPlacement();
                };
            };
            Loaded += delegate { Place(); AnnounceUpdate(); Tick(); };
            // 내용이 채워지며 높이가 바뀌므로, 아직 옮긴 적 없는 위젯은 화면 아래쪽에 다시 맞춘다.
            SizeChanged += delegate { if (IsLoaded && Settings.Current.Left == null) Place(); };
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            Closed += delegate { timer.Stop(); tray.Visible = false; tray.Dispose(); };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        // ---- 이동: 더블클릭한 뒤에만 끌 수 있다 ----

        void OnPress(object sender, MouseButtonEventArgs e)
        {
            bool doubleClick = e.ClickCount == 2;
            if (doubleClick) SetMovable(true);
            if (!movable || e.ButtonState != MouseButtonState.Pressed) return;

            double left = Left, top = Top;
            DragMove(); // 버튼을 뗄 때 돌아온다
            bool moved = Left != left || Top != top;
            if (moved)
            {
                Settings.Current.Left = Left;
                Settings.Current.Top = Top;
                Settings.Current.Save();
            }
            // 더블클릭만 하고 손을 뗐으면, 이어서 끌 수 있도록 이동 상태를 유지한다.
            if (moved || !doubleClick) SetMovable(false);
        }

        void SetMovable(bool on)
        {
            movable = on;
            moveTimeout.Stop();
            if (on) moveTimeout.Start();
            outline.BorderBrush = on ? Theme.App.Good : Theme.App.Edge;
            title.Text = on ? "끌어서 옮기세요" : "남은 한도";
            Cursor = on ? Cursors.SizeAll : null;
        }

        void Tick()
        {
            foreach (ServicePanel panel in panels) panel.Tick();
            DateTime? oldest = panels.Select(p => p.UpdatedUtc).Where(t => t != null).Min();
            updated.Text = oldest == null ? "" : Ui.AgeText(oldest.Value);
            ApplyPlacement();
            if (Updater.Enabled && DateTime.UtcNow - lastUpdateCheckUtc >= UpdateInterval) CheckForUpdate();
        }

        /// <summary>설정에 맞춰 바탕화면과 작업 표시줄 표시를 켜고 끈다.</summary>
        void ApplyPlacement()
        {
            bool inTaskbar = Settings.Current.ShowInTaskbar && panels.Count > 0;
            // 작업 표시줄에 보여줄 것이 없으면 설정과 관계없이 바탕화면에 남아 안내한다.
            bool onDesktop = Settings.Current.ShowOnDesktop || !inTaskbar || peeking;
            if (onDesktop && !IsVisible) Show();
            if (!onDesktop && IsVisible) Hide();

            // 탐색기가 다시 시작되면 창이 사라지므로 다시 만든다.
            if (!inTaskbar || !TaskbarWindow.Available)
            {
                if (taskbar != null) taskbar.Close();
                return;
            }
            if (taskbar == null)
            {
                taskbar = new TaskbarWindow();
                taskbar.MouseRightButtonUp += delegate { OpenMenu(null, true); };
                taskbar.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (e.ClickCount == 2) BringToFront();
                };
                taskbar.Closed += delegate { taskbar = null; };
                taskbar.Show();
            }
            taskbar.Show(panels);
        }

        /// <summary>작업 표시줄에서 더블클릭했을 때. 바탕화면 위젯을 다른 창에 가려질 때까지 맨 앞에 보여 준다.</summary>
        void BringToFront()
        {
            if (!IsVisible)
            {
                peeking = true;
                Show();
            }
            if (layer != null) layer.BringToFront();
        }

        // ---- 업데이트 ----

        async void CheckForUpdate()
        {
            if (updating) return;
            updating = true;
            lastUpdateCheckUtc = DateTime.UtcNow;
            update.Header = VersionText + " · 확인 중";
            string status;
            try { status = await Updater.Run() ? "설치 중" : "최신 버전"; }
            catch (Exception e)
            {
                status = "업데이트 확인 실패";
                update.ToolTip = e.Message;
            }
            update.Header = VersionText + " · " + status;
            updating = false;
        }

        static string VersionText { get { return "버전 " + Updater.Current.ToString(3); } }

        /// <summary>업데이트된 뒤 처음 켜졌으면 트레이 알림으로 알려 준다.</summary>
        void AnnounceUpdate()
        {
            string now = Updater.Current.ToString(3), before = Settings.Current.LastVersion;
            if (before == now) return;
            Settings.Current.LastVersion = now;
            Settings.Current.Save();
            if (before != null) tray.ShowBalloonTip(8000, "사용량 위젯", now + " 버전으로 업데이트했어요", Forms.ToolTipIcon.None);
        }

        ServicePanel PanelFor(UsageSource source)
        {
            ServicePanel panel;
            if (known.TryGetValue(source.Id, out panel)) return panel;
            panel = new ServicePanel(source);
            panel.ResetFound += delegate(string name, string text)
            {
                if (panels.Contains(panel)) tray.ShowBalloonTip(10000, name, text, Forms.ToolTipIcon.None);
            };
            known.Add(source.Id, panel);
            return panel;
        }

        /// <summary>선택된 서비스만 화면에 올린다.</summary>
        void ShowServices()
        {
            List<string> visible = Settings.Current.Visible;
            List<ServicePanel> ordered = new List<ServicePanel>();
            list.Children.Clear();
            foreach (UsageSource source in visible.Select(id => UsageSource.All.FirstOrDefault(s => s.Id == id)).Where(s => s != null))
            {
                ServicePanel panel = PanelFor(source);
                if (ordered.Count > 0)
                    list.Children.Add(new Border
                    {
                        Height = 1,
                        Background = Theme.App.Edge,
                        Margin = new Thickness(0, 12, 0, 10)
                    });
                list.Children.Add(panel);
                ordered.Add(panel);
            }
            panels.Clear();
            panels.AddRange(ordered);
            if (panels.Count == 0)
            {
                TextBlock empty = Ui.Text("오른쪽 위 톱니바퀴를 눌러 표시할 LLM을 선택하세요", 12, Theme.App.Text, FontWeights.Normal);
                empty.TextWrapping = TextWrapping.Wrap;
                list.Children.Add(empty);
            }
        }

        // ---- 메뉴와 트레이 ----

        ContextMenu BuildMenu()
        {
            ContextMenu menu = new ContextMenu { FontFamily = FontFamily };

            MenuItem refresh = new MenuItem { Header = "지금 새로고침" };
            refresh.Click += delegate { foreach (ServicePanel panel in panels) panel.Refresh(); };

            MenuItem services = new MenuItem { Header = "표시할 LLM" };
            // 목록을 펼칠 때 로그인 상태를 확인한다. 확인이 끝나는 대로 글자가 바뀐다.
            services.SubmenuOpened += delegate
            {
                foreach (UsageSource source in UsageSource.All) PanelFor(source).CheckStatus();
            };
            foreach (UsageSource source in UsageSource.All)
            {
                string id = source.Id;
                MenuItem item = new MenuItem
                {
                    Header = source.Name,
                    IsCheckable = true,
                    StaysOpenOnClick = true,
                    IsChecked = Settings.Current.Visible.Contains(id)
                };
                ServicePanel status = PanelFor(source);
                item.Click += delegate
                {
                    // 설치나 로그인이 필요하면 바로 묻는다. 위젯은 다른 창 뒤에 있어 거기 생긴 버튼이 보이지 않을 수 있다.
                    if (item.IsChecked && status.PendingAction != null)
                    {
                        menu.IsOpen = false;
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            item.IsChecked = status.AskToAct();
                            if (item.IsChecked) SetVisible(id, true);
                        }));
                    }
                    else SetVisible(id, item.IsChecked);
                };
                services.Items.Add(item);
                Action show = delegate { item.InputGestureText = status.LoginStatus; };
                status.StatusChanged += show;
                show();
            }

            MenuItem keys = new MenuItem { Header = "API 키" };
            MenuItem onDesktop = new MenuItem { Header = "바탕화면에 표시", IsCheckable = true };
            MenuItem inTaskbar = new MenuItem { Header = "작업 표시줄에 표시", IsCheckable = true };
            foreach (MenuItem item in new[] { onDesktop, inTaskbar })
            {
                ToolTipService.SetShowOnDisabled(item, true);
                item.Click += delegate
                {
                    Settings.Current.ShowOnDesktop = onDesktop.IsChecked;
                    Settings.Current.ShowInTaskbar = inTaskbar.IsChecked;
                    Settings.Current.Save();
                    ApplyPlacement();
                };
            }
            MenuItem startup = new MenuItem { Header = "윈도우 시작 시 실행", IsCheckable = true };
            startup.Click += delegate
            {
                try { Settings.RunAtStartup = startup.IsChecked; }
                catch (Exception e) { MessageBox.Show("시작 프로그램을 바꾸지 못했습니다.\n" + e.Message, Title); }
            };
            MenuItem exit = new MenuItem { Header = "종료" };
            exit.Click += delegate { Close(); };

            menu.Opened += delegate
            {
                onDesktop.IsChecked = Settings.Current.ShowOnDesktop;
                inTaskbar.IsChecked = Settings.Current.ShowInTaskbar;
                // 하나만 켜져 있으면 그것은 끌 수 없다.
                onDesktop.IsEnabled = inTaskbar.IsChecked;
                inTaskbar.IsEnabled = onDesktop.IsChecked;
                onDesktop.ToolTip = onDesktop.IsEnabled ? null : OnePlaceNeeded;
                inTaskbar.ToolTip = inTaskbar.IsEnabled ? null : OnePlaceNeeded;
                ShowPendingActions(menu);
                startup.IsChecked = Settings.RunAtStartup;
                keys.Items.Clear();
                foreach (ServicePanel panel in panels.Where(p => p.Source.UsesKey))
                {
                    ServicePanel target = panel;
                    MenuItem item = new MenuItem { Header = panel.Source.Name + "…" };
                    item.Click += delegate { target.EditKey(); };
                    keys.Items.Add(item);
                }
                keys.Visibility = keys.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            };

            menu.Items.Add(refresh);
            menu.Items.Add(new Separator());
            menu.Items.Add(services);
            menu.Items.Add(keys);
            transparency = BuildTransparencyItem();
            menu.Items.Add(transparency);
            menu.Items.Add(onDesktop);
            menu.Items.Add(inTaskbar);
            menu.Items.Add(startup);
            menu.Items.Add(new Separator());
            update.Header = VersionText + (Updater.Enabled ? " · 업데이트 확인" : "");
            update.IsEnabled = Updater.Enabled;
            update.Click += delegate { CheckForUpdate(); };
            menu.Items.Add(update);
            menu.Items.Add(exit);
            return menu;
        }

        void SetVisible(string id, bool visible)
        {
            Settings.Current.Visible.Remove(id);
            if (visible) Settings.Current.Visible.Add(id);
            Settings.Current.Save();
            ShowServices();
            Tick();
        }

        const string OnePlaceNeeded = "바탕화면과 작업 표시줄 중 하나에는 표시해야 합니다";

        /// <summary>바탕화면 위젯이 꺼져 있으면 거기 있던 로그인 같은 버튼을 메뉴 맨 위에 넣는다.</summary>
        void ShowPendingActions(ContextMenu menu)
        {
            while (menu.Items.Count > 0 && ((FrameworkElement)menu.Items[0]).Tag == (object)pendingTag) menu.Items.RemoveAt(0);
            if (IsVisible) return;

            int index = 0;
            foreach (ServicePanel panel in panels.Where(p => p.PendingAction != null))
            {
                ServicePanel target = panel;
                StackPanel header = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
                header.Children.Add(new TextBlock { Text = panel.Source.Name + " " + panel.PendingAction + "…" });
                header.Children.Add(new TextBlock { Text = panel.PendingHint, FontSize = 11, Opacity = 0.7 });
                MenuItem item = new MenuItem { Header = header, Tag = pendingTag };
                item.Click += delegate { target.Act(); };
                menu.Items.Insert(index++, item);
            }
            if (index > 0) menu.Items.Insert(index, new Separator { Tag = pendingTag });
        }

        MenuItem BuildTransparencyItem()
        {
            TextBlock label = new TextBlock();
            Slider slider = new Slider
            {
                Minimum = 0,
                Maximum = Settings.MaxTransparency,
                Width = 170,
                SmallChange = 5,
                LargeChange = 10,
                TickFrequency = 5,
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                Margin = new Thickness(0, 4, 0, 0),
                Value = Settings.Current.Transparency
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, "배경 투명도");
            Action show = delegate { label.Text = "배경 투명도 " + Settings.Current.Transparency + "%"; };
            show();
            slider.ValueChanged += delegate
            {
                Settings.Current.Transparency = (int)slider.Value;
                show();
                ApplyTransparency();
                Settings.Current.Save();
            };
            StackPanel panel = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
            panel.Children.Add(label);
            panel.Children.Add(slider);
            return new MenuItem { Header = panel, StaysOpenOnClick = true };
        }

        void ApplyTransparency()
        {
            card.Opacity = 1 - Settings.Current.Transparency / 100.0;
        }

        void BuildTray()
        {
            using (System.IO.Stream stream = Ui.Resource("app.ico"))
                tray.Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            tray.Text = Title;
            tray.Visible = true;
            tray.MouseUp += delegate(object sender, Forms.MouseEventArgs e)
            {
                OpenMenu(null);
            };
        }

        /// <summary>버튼 아래에, 버튼이 없으면 마우스 위치에 설정 메뉴를 연다.</summary>
        void OpenMenu(UIElement button, bool fromTaskbar = false)
        {
            // 투명도는 바탕화면 위젯에만 적용된다.
            transparency.Visibility = IsVisible && !fromTaskbar ? Visibility.Visible : Visibility.Collapsed;
            // 창이 활성 상태여야 메뉴 밖을 눌렀을 때 메뉴가 닫힌다.
            (IsVisible || taskbar == null ? this : (Window)taskbar).Activate();
            menu.PlacementTarget = button;
            menu.Placement = button == null ? PlacementMode.MousePoint : PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // ---- 위치 ----

        /// <summary>저장된 위치로 옮긴다. 모니터 구성이 바뀌어 화면 밖이면 오른쪽 아래로 되돌린다.</summary>
        void Place()
        {
            double? left = Settings.Current.Left, top = Settings.Current.Top;
            Rect screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                    SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (left != null && top != null && screens.Contains(new Point(left.Value + Width / 2, top.Value + 30)))
            {
                Left = left.Value;
                Top = top.Value;
                return;
            }
            Left = SystemParameters.WorkArea.Right - Width - 10;
            Top = Math.Max(SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Bottom - ActualHeight - 10);
        }

        /// <summary>이미 실행 중인데 또 실행했을 때. 위젯은 다른 창 위로 나오지 않으므로 알림으로 알려 준다.</summary>
        public void AnnounceRunning()
        {
            tray.ShowBalloonTip(5000, "사용량 위젯", IsVisible ? "바탕화면에서 실행 중이에요. Win+D를 누르면 보여요."
                : "작업 표시줄 시계 왼쪽에서 실행 중이에요.", Forms.ToolTipIcon.None);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            // .NET 기본값에는 TLS 1.2가 빠져 있을 수 있다.
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;

            bool first;
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\UsageWidget.Show", out first))
            using (EventWaitHandle exit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\UsageWidget.Exit"))
            {
                if (!first)
                {
                    show.Set(); // 이미 실행 중이면 그 위젯이 알림을 띄우게 하고 끝낸다
                    return;
                }
                Application app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                WidgetWindow window = new WidgetWindow();
                OnSignal(show, window, window.AnnounceRunning);
                OnSignal(exit, window, window.Close); // 설치 프로그램이 파일을 바꾸기 전에 보낸다
                app.Run(window);
            }
        }

        static void OnSignal(WaitHandle signal, DispatcherObject target, Action action)
        {
            ThreadPool.RegisterWaitForSingleObject(signal,
                delegate { target.Dispatcher.BeginInvoke(action); }, null, Timeout.Infinite, false);
        }
    }
}
