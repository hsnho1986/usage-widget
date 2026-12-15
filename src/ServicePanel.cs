using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace UsageWidget
{
    /// <summary>한도 한 줄: 이름, 남은 비율 막대, 퍼센트, 초기화 시각.</summary>
    class LimitRow : StackPanel
    {
        readonly ColumnDefinition filled = new ColumnDefinition();
        readonly ColumnDefinition empty = new ColumnDefinition();
        readonly Border bar = new Border { CornerRadius = new CornerRadius(3) };
        readonly TextBlock name = Ui.Text("", 12, Theme.App.Text, FontWeights.Normal);
        readonly TextBlock percent = Ui.Text("", 13, Theme.App.Text, FontWeights.SemiBold);
        readonly TextBlock reset = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);

        public LimitRow()
        {
            Margin = new Thickness(0, 8, 0, 0);

            DockPanel line = new DockPanel();
            percent.Width = name.Width = 42;
            percent.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(percent, Dock.Right);
            DockPanel.SetDock(name, Dock.Left);

            Grid fill = new Grid();
            fill.ColumnDefinitions.Add(filled);
            fill.ColumnDefinitions.Add(empty);
            fill.Children.Add(bar);

            line.Children.Add(percent);
            line.Children.Add(name);
            line.Children.Add(new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = Theme.App.Track,
                VerticalAlignment = VerticalAlignment.Center,
                Child = fill
            });

            reset.Margin = new Thickness(42, 1, 0, 0);
            Children.Add(line);
            Children.Add(reset);
        }

        public void Show(LimitWindow window)
        {
            int remaining = window.RemainingPercent();
            filled.Width = new GridLength(remaining, GridUnitType.Star);
            empty.Width = new GridLength(100 - remaining, GridUnitType.Star);
            bar.Background = Theme.App.ForRemaining(remaining);
            name.Text = window.Label();
            percent.Text = remaining + "%";
            percent.Foreground = remaining <= 20 ? Theme.App.ForRemaining(remaining) : Theme.App.Text;
            reset.Text = Ui.ResetText(window.ResetsAtUtc);
            ToolTip = window.ResetsAtUtc == null ? null : Ui.LocalTime(window.ResetsAtUtc.Value) + " 초기화";
        }
    }

    /// <summary>서비스 하나의 영역. 언제 조회할지 정하고 마지막 결과를 보여준다.</summary>
    class ServicePanel : StackPanel
    {
        static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(30);
        static readonly TimeSpan NoticeLifetime = TimeSpan.FromHours(24);
        static readonly TimeSpan InstallCheckInterval = TimeSpan.FromSeconds(15);

        public readonly UsageSource Source;
        /// <summary>깜짝 초기화를 발견했을 때. 인자는 서비스 이름과 안내 문구.</summary>
        public event Action<string, string> ResetFound;
        /// <summary>조회를 시작하거나 끝냈을 때.</summary>
        public event Action StatusChanged;

        readonly ServiceState state;
        readonly TextBlock plan = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);
        readonly StackPanel rows = new StackPanel();
        readonly TextBlock credits = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);
        readonly TextBlock creditsLink = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);
        readonly TextBlock noticeText = Ui.Text("", 11.5, Theme.App.Text, FontWeights.Normal);
        readonly Border notice;
        readonly TextBlock message = Ui.Text("", 11, Theme.App.Muted, FontWeights.Normal);
        readonly Button action = new Button();

        UsageResult latest;
        DateTime lastAttemptUtc;
        int failures;
        bool busy;
        readonly ActivityProbe probe;
        bool probing;
        bool active;

        public ServicePanel(UsageSource source)
        {
            Source = source;
            state = StateStore.Get(source.Id);
            if (source.ActivityDir != null) probe = new ActivityProbe(source.ActivityDir);

            DockPanel header = new DockPanel();
            plan.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(plan, Dock.Right);
            header.Children.Add(plan);
            Image mark = Ui.Mark(source.Id, Theme.App.Dark);
            DockPanel.SetDock(mark, Dock.Left);
            header.Children.Add(mark);
            TextBlock title = Ui.Text(source.Name, 13, Theme.App.Text, FontWeights.SemiBold);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            header.Children.Add(title);
            Children.Add(header);

            noticeText.TextWrapping = TextWrapping.Wrap;
            notice = new Border
            {
                Background = Theme.App.NoticeBack,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Child = noticeText
            };
            Children.Add(notice);
            Children.Add(rows);

            credits.Margin = new Thickness(0, 7, 0, 0);
            Children.Add(credits);

            Hyperlink link = new Hyperlink(new Run("초기화권은 " + Source.Company + " 사이트에서 확인")) { Foreground = Theme.App.Muted };
            link.Click += delegate { Process.Start(Source.CreditsUrl); };
            creditsLink.Inlines.Add(link);
            creditsLink.Margin = credits.Margin;
            Children.Add(creditsLink);

            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(0, 6, 0, 0);
            Children.Add(message);

            action.FontSize = 12;
            action.Padding = new Thickness(10, 4, 10, 4);
            action.Margin = new Thickness(0, 8, 0, 0);
            action.HorizontalAlignment = HorizontalAlignment.Left;
            action.Cursor = Cursors.Hand;
            action.Click += delegate { Act(); };
            Children.Add(action);

            Render();
        }

        bool HasData { get { return state.Last != null && state.Last.Windows.Count > 0; } }

        public List<LimitWindow> Limits { get { return HasData ? state.Last.Windows : new List<LimitWindow>(); } }

        public DateTime? UpdatedUtc { get { return HasData ? state.LastUtc : (DateTime?)null; } }

        // ---- 언제 조회할지 ----

        public void Tick()
        {
            WatchActivity();
            Render();
            if (!busy && Due(DateTime.UtcNow)) Refresh();
        }

        bool Due(DateTime now)
        {
            TimeSpan since = now - lastAttemptUtc;
            // 파일이 있는지만 보는 일이라, 설치를 마치면 곧 알아채도록 자주 확인한다.
            if (NotInstalled) return since >= InstallCheckInterval;
            // 실패가 이어지면 간격을 두 배씩 늘려 서버와 도구를 계속 두드리지 않는다.
            double backoff = Source.Interval.TotalSeconds * Math.Pow(2, Math.Min(failures, 8));
            TimeSpan interval = failures == 0 ? Source.Interval
                : TimeSpan.FromSeconds(Math.Min(backoff, MaxBackoff.TotalSeconds));
            if (since >= interval) return true;
            if (failures > 0) return false;
            return (active && since >= Source.ActiveInterval) || ResetPassed(now);
        }

        bool ResetPassed(DateTime now)
        {
            return HasData && state.Last.Windows.Any(w =>
                w.ResetsAtUtc != null && w.ResetsAtUtc <= now && lastAttemptUtc < w.ResetsAtUtc);
        }

        async void WatchActivity()
        {
            if (probe == null || probing) return;
            probing = true;
            if (await Task.Run(() => probe.Changed())) active = true;
            probing = false;
        }

        // ---- 조회 ----

        public async void Refresh()
        {
            if (busy) return;
            busy = true;
            active = false;
            lastAttemptUtc = DateTime.UtcNow;
            if (StatusChanged != null) StatusChanged();
            UsageResult result;
            try { result = await Task.Run(() => Source.Fetch()); }
            catch (Exception e) { result = UsageResult.Of(UsageStatus.Failed, e.Message); }
            busy = false;
            Accept(result, DateTime.UtcNow);
        }

        void Accept(UsageResult result, DateTime now)
        {
            latest = result;
            failures = result.Status == UsageStatus.Ok || NotInstalled ? 0 : failures + 1;
            if (result.Status == UsageStatus.Ok)
            {
                string found = ResetDetector.Detect(state.Last, state.LastUtc, result, now);
                state.Last = result;
                state.LastUtc = now;
                if (found != null)
                {
                    // 개수를 모르면 사용자가 초기화권을 쓴 것과 구분할 수 없다.
                    if (Source.CreditsUrl != null) found += " 초기화권을 직접 썼다면 그 때문이에요.";
                    state.Notice = found;
                    state.NoticeUtc = now;
                    if (ResetFound != null) ResetFound(Source.Name, found);
                }
                StateStore.Save();
            }
            else if (result.Status == UsageStatus.LoginRequired || result.Status == UsageStatus.KeyRequired)
            {
                state.Last = null; // 다른 계정으로 로그인할 수 있으니 이전 수치와 비교하지 않는다
                state.Notice = null;
                StateStore.Save();
            }
            Render();
            if (StatusChanged != null) StatusChanged();
        }

        // ---- 로그인, 키 입력, 설치 안내 ----

        /// <summary>LLM 목록에 붙이는 로그인 상태. API 키를 쓰는 서비스는 키가 맞으면 로그인된 것으로 본다.</summary>
        public string LoginStatus
        {
            get
            {
                if (latest == null) return busy ? "(Checking...)" : "";
                switch (latest.Status)
                {
                    case UsageStatus.Ok: return "(Logged in)";
                    case UsageStatus.LoginRequired:
                    case UsageStatus.KeyRequired: return "(Logged out)";
                    case UsageStatus.NotInstalled: return "(Not installed)";
                    default: return HasData ? "(Logged in)" : "(Unknown)"; // 일시적인 실패는 로그아웃이 아니다
                }
            }
        }

        /// <summary>화면에 올리지 않은 서비스의 상태를 알고 싶을 때. 방금 확인했으면 다시 묻지 않는다.</summary>
        public void CheckStatus()
        {
            if (NotInstalled || DateTime.UtcNow - lastAttemptUtc >= Source.Interval) Refresh();
        }

        bool NotInstalled { get { return latest != null && latest.Status == UsageStatus.NotInstalled; } }

        /// <summary>한도를 보기 전에 사용자가 해야 할 일. 할 일이 없으면 null.</summary>
        public string PendingAction
        {
            get
            {
                if (latest == null || !action.IsEnabled) return null;
                return latest.Status == UsageStatus.LoginRequired ? "로그인"
                    : latest.Status == UsageStatus.KeyRequired ? "API 키 입력"
                    : latest.Status == UsageStatus.NotInstalled ? "설치 안내 열기" : null;
            }
        }

        public string PendingHint
        {
            get
            {
                return latest.Status == UsageStatus.LoginRequired
                    ? "🔒 " + Source.Company + " 공식 화면에서 로그인하며, 정보는 이 PC에만 저장됩니다"
                    : latest.Status == UsageStatus.KeyRequired ? "🔒 키는 이 PC에만 암호화해서 저장합니다" : latest.Error;
            }
        }

        /// <summary>LLM 목록에서 골랐을 때. 할 일을 창으로 알리고, 사용자가 그만두면 false.</summary>
        public bool AskToAct()
        {
            if (latest.Status == UsageStatus.KeyRequired) return EditKey();
            string text = NotInstalled
                ? Source.Name + " 한도를 보려면 " + Source.Company + "의 명령줄 도구(CLI)를 먼저 설치해야 합니다.\n\n"
                    + "설치 안내 페이지를 열어 설치를 마치면, 위젯이 저절로 알아채고 위젯과 설정 메뉴에 로그인 버튼을 보여 줍니다."
                : Source.Name + " 한도를 보려면 처음 한 번 로그인해야 합니다.\n\n" + PendingHint + ".";
            if (!PromptDialog.Ask(Source.Name, text, PendingAction)) return false;
            Act();
            return true;
        }

        public async void Act()
        {
            if (latest == null || !action.IsEnabled) return;
            if (latest.Status == UsageStatus.NotInstalled) Process.Start(Source.HelpUrl);
            else if (latest.Status == UsageStatus.KeyRequired) EditKey();
            else if (latest.Status == UsageStatus.LoginRequired)
            {
                action.IsEnabled = false;
                message.Text = "새로 열린 " + Source.Company + " 공식 화면에서 로그인을 마쳐 주세요. 비밀번호는 위젯을 거치지 않습니다.";
                string error = null;
                try { await Task.Run(() => Source.Login()); }
                catch (Exception e) { error = e.Message; }
                action.IsEnabled = true;
                if (error == null) Retry();
                else message.Text = "로그인 창을 열지 못했습니다: " + error;
            }
        }

        public bool EditKey()
        {
            if (!KeyDialog.Ask(Source)) return false;
            Retry();
            return true;
        }

        void Retry()
        {
            failures = 0;
            Refresh();
        }

        // ---- 화면 ----

        /// <summary>저장된 결과로 다시 그린다. 남은 시간 표시도 여기서 갱신된다.</summary>
        public void Render()
        {
            int count = HasData ? state.Last.Windows.Count : 0;
            while (rows.Children.Count < count) rows.Children.Add(new LimitRow());
            while (rows.Children.Count > count) rows.Children.RemoveAt(rows.Children.Count - 1);
            for (int i = 0; i < count; i++) ((LimitRow)rows.Children[i]).Show(state.Last.Windows[i]);
            plan.Text = HasData ? Ui.Capitalize(state.Last.Plan) : "";

            bool hasCredits = HasData && state.Last.ResetCredits != null;
            credits.Visibility = Shown(hasCredits);
            creditsLink.Visibility = Shown(HasData && !hasCredits && Source.CreditsUrl != null);
            if (hasCredits)
            {
                credits.Text = "보유한 초기화권 " + state.Last.ResetCredits + "개";
                if (state.Last.ResetCredits > 0 && state.Last.ResetCreditExpiresUtc != null)
                    credits.Text += " · " + state.Last.ResetCreditExpiresUtc.Value.ToLocalTime().ToString("M월 d일") + " 만료";
            }

            bool hasNotice = state.Notice != null && DateTime.UtcNow - state.NoticeUtc < NoticeLifetime;
            notice.Visibility = Shown(hasNotice);
            if (hasNotice) noticeText.Text = state.Notice;

            if (!action.IsEnabled) return; // 로그인 진행 중에는 안내 문구를 유지한다
            string text = null, button = null;
            if (latest == null) text = HasData ? null : "불러오는 중";
            else switch (latest.Status)
            {
                case UsageStatus.LoginRequired:
                    text = "처음 한 번 로그인하면 한도가 표시됩니다.\n🔒 " + Source.Company + " 공식 화면에서 로그인하며, 로그인 정보는 이 PC에만 저장됩니다. 위젯에는 서버가 없어 개발자에게도 전송되지 않습니다.";
                    button = "로그인";
                    break;
                case UsageStatus.KeyRequired:
                    text = (latest.Error ?? "API 키를 넣으면 한도가 표시됩니다") + ".\n🔒 키는 이 PC에만 암호화해서 저장합니다.";
                    button = "API 키 입력";
                    break;
                case UsageStatus.NotInstalled:
                    text = latest.Error;
                    button = "설치 안내 열기";
                    break;
                case UsageStatus.Failed:
                    text = HasData ? "갱신 실패 · " + Ui.LocalTime(state.LastUtc) + " 기준" : latest.Error;
                    break;
            }
            message.Text = text ?? "";
            message.ToolTip = latest == null ? null : latest.Error;
            message.Visibility = Shown(text != null);
            action.Content = button;
            action.Visibility = Shown(button != null);
        }

        static Visibility Shown(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }
    }
}
