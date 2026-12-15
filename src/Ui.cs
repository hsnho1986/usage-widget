using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace UsageWidget
{
    class Palette
    {
        public readonly bool Dark;
        public readonly Brush Card, Edge, Text, Muted, Track, Good, Low, Critical, NoticeBack;

        public Palette(bool dark)
        {
            Dark = dark;
            Card = Make(dark ? "#1F2023" : "#FFFFFF");
            Edge = Make(dark ? "#26FFFFFF" : "#1F000000");
            Text = Make(dark ? "#F2F2F3" : "#1C1D20");
            Muted = Make(dark ? "#A6A8AD" : "#63666D");
            Track = Make(dark ? "#3A3C41" : "#E4E5E8");
            Good = Make(dark ? "#4CB782" : "#2B9A66");
            Low = Make(dark ? "#E5A13A" : "#C77700");
            Critical = Make(dark ? "#F0645A" : "#D13438");
            NoticeBack = Make(dark ? "#23443A" : "#E3F5EC");
        }

        protected static Brush Make(string hex)
        {
            SolidColorBrush brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        public Brush ForRemaining(int percent)
        {
            return percent <= 10 ? Critical : percent <= 20 ? Low : Good;
        }
    }

    /// <summary>작업 표시줄은 반투명 회색이라 막대 바탕을 더 진하게 한다.</summary>
    class TaskbarPalette : Palette
    {
        public new readonly Brush Track;

        public TaskbarPalette(bool dark) : base(dark)
        {
            Track = Make(dark ? "#40FFFFFF" : "#30000000");
        }
    }

    static class Theme
    {
        public static readonly Palette App = new Palette(IsDark("AppsUseLightTheme"));
        public static readonly TaskbarPalette Taskbar = new TaskbarPalette(IsDark("SystemUsesLightTheme"));

        static bool IsDark(string setting)
        {
            object light = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", setting, 1);
            return light is int && (int)light == 0;
        }
    }

    static class Ui
    {
        static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

        public static TextBlock Text(string text, double size, Brush color, FontWeight weight)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = color,
                FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>테두리 없이 아이콘만 있는 버튼. 마우스를 올리거나 키보드로 선택하면 배경이 나타난다.</summary>
        public static Button IconButton(string glyph, string label)
        {
            Button button = new Button
            {
                Content = glyph,
                ToolTip = label,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 13,
                Width = 24,
                Height = 24,
                Foreground = Theme.App.Muted,
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(6, -3, -5, -3),
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                    "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                    "<Border x:Name='back' CornerRadius='6' Background='Transparent'>" +
                    "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                    "<ControlTemplate.Triggers>" +
                    "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='back' Property='Background' Value='#30808080'/></Trigger>" +
                    "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='back' Property='Background' Value='#30808080'/></Trigger>" +
                    "</ControlTemplate.Triggers></ControlTemplate>")
            };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            return button;
        }

        public static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        /// <summary>앱 아이콘에서 지정한 크기에 가장 잘 맞는 그림.</summary>
        public static ImageSource AppIcon(int size)
        {
            using (Stream stream = Resource("app.ico"))
            {
                BitmapDecoder decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                BitmapFrame best = decoder.Frames[0];
                foreach (BitmapFrame frame in decoder.Frames)
                    if (Math.Abs(frame.PixelWidth - size) < Math.Abs(best.PixelWidth - size)) best = frame;
                return best;
            }
        }

        /// <summary>서비스의 공식 마크. 단색 마크는 어두운 테마용 그림을 따로 쓴다.</summary>
        public static Image Mark(string id, bool dark)
        {
            Image image = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0) };
            using (Stream stream = (dark ? Resource(id + ".dark.png") : null) ?? Resource(id + ".png"))
                image.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }

        public static string LocalTime(DateTime utc)
        {
            return utc.ToLocalTime().ToString("M월 d일(ddd) HH:mm", Korean);
        }

        public static string ResetText(DateTime? resetsAtUtc)
        {
            if (resetsAtUtc == null) return "초기화 시각 없음";
            TimeSpan left = resetsAtUtc.Value - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return "초기화됨 · 갱신 대기";
            if (left.TotalHours >= 24) return LocalTime(resetsAtUtc.Value) + " 초기화";

            int minutes = Math.Max(1, (int)Math.Round(left.TotalMinutes));
            if (minutes < 60) return minutes + "분 후 초기화";
            return minutes % 60 == 0
                ? minutes / 60 + "시간 후 초기화"
                : minutes / 60 + "시간 " + minutes % 60 + "분 후 초기화";
        }

        public static string AgeText(DateTime utc)
        {
            TimeSpan age = DateTime.UtcNow - utc;
            if (age.TotalSeconds < 60) return "방금 갱신";
            if (age.TotalMinutes < 60) return (int)age.TotalMinutes + "분 전 갱신";
            return LocalTime(utc) + " 갱신";
        }

        public static string Capitalize(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
    }

    /// <summary>안내 문구와 실행·취소 버튼이 있는 창.</summary>
    class PromptDialog : Window
    {
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(18) };
        protected readonly DockPanel Buttons = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };

        protected PromptDialog(string title, string text, string accept)
        {
            Title = title;
            Icon = Ui.AppIcon(32);
            Width = 380;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            Topmost = true;

            Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            Button ok = MakeButton(accept, 8);
            ok.IsDefault = true;
            ok.Click += delegate { DialogResult = true; };
            Button cancel = MakeButton("취소", 8);
            cancel.IsCancel = true;
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            Buttons.Children.Add(ok);
            Buttons.Children.Add(cancel);
            Body.Children.Add(Buttons);
            Content = Body;
        }

        protected static Button MakeButton(string text, double left)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(14, 4, 14, 4),
                Margin = new Thickness(left, 0, 0, 0)
            };
        }

        /// <summary>실행 버튼을 눌렀으면 true.</summary>
        public static bool Ask(string title, string text, string accept)
        {
            PromptDialog dialog = new PromptDialog(title, text, accept);
            dialog.Loaded += delegate { dialog.Activate(); };
            return dialog.ShowDialog() == true;
        }
    }

    /// <summary>API 키 입력 창.</summary>
    class KeyDialog : PromptDialog
    {
        readonly PasswordBox box = new PasswordBox { Padding = new Thickness(4, 5, 4, 5), Margin = new Thickness(0, 12, 0, 0) };

        KeyDialog(UsageSource source) : base(source.Name + " API 키",
            "🔒 키는 이 PC에만 암호화해서 저장합니다. 이 위젯에는 서버가 없어서 개발자에게도 전송되지 않습니다. " +
            source.Company + "에 남은 한도를 물을 때만 " + source.Company + " 서버로 직접 보냅니다.\n\n비워 두고 저장하면 지워집니다.",
            "저장")
        {
            System.Windows.Automation.AutomationProperties.SetName(box, "API 키");
            Body.Children.Insert(1, box);
            Button help = MakeButton("키 발급 페이지", 0);
            help.Click += delegate { System.Diagnostics.Process.Start(source.HelpUrl); };
            Buttons.Children.Insert(0, help);
            Loaded += delegate { Activate(); box.Focus(); };
        }

        /// <summary>저장했으면 true.</summary>
        public static bool Ask(UsageSource source)
        {
            KeyDialog dialog = new KeyDialog(source);
            if (dialog.ShowDialog() != true) return false;
            KeyStore.Set(source.Id, dialog.box.Password);
            return true;
        }
    }
}
