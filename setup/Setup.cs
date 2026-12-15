using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("사용량 위젯 설치")]
[assembly: AssemblyProduct("사용량 위젯")]

namespace UsageWidgetSetup
{
    /// <summary>현재 사용자에게만 설치한다. 관리자 권한이 필요 없다.</summary>
    static class Installer
    {
        public const string AppName = "사용량 위젯";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\UsageWidget";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "UsageWidget";

        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "UsageWidget");
        public static readonly string Exe = Path.Combine(Dir, "UsageWidget.exe");
        static readonly string Uninstaller = Path.Combine(Dir, "Uninstall.exe");
        static readonly string StartMenu = Link(Environment.SpecialFolder.Programs);
        static readonly string Desktop = Link(Environment.SpecialFolder.DesktopDirectory);
        static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".usage-widget");

        static string Link(Environment.SpecialFolder folder)
        {
            return Path.Combine(Environment.GetFolderPath(folder), AppName + ".lnk");
        }

        public static bool Installed { get { return File.Exists(Exe); } }
        public static bool HasDesktopLink { get { return File.Exists(Desktop); } }

        public static bool StartsWithWindows
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(RunName) != null;
            }
        }

        /// <summary>자동 업데이트. 창을 띄우지 않고 기존 선택을 유지하며, 실패해도 위젯은 다시 켠다.</summary>
        public static void Update()
        {
            try { Install(HasDesktopLink, StartsWithWindows); }
            catch (Exception e)
            {
                Directory.CreateDirectory(DataDir);
                File.AppendAllText(Path.Combine(DataDir, "update.log"), DateTime.Now.ToString("s") + " " + e.Message + Environment.NewLine);
            }
            if (Installed) Process.Start(Exe);
        }

        public static void Install(bool desktopLink, bool startWithWindows)
        {
            CloseWidget();
            Directory.CreateDirectory(Dir);
            using (Stream app = Assembly.GetExecutingAssembly().GetManifestResourceStream("UsageWidget.exe"))
            using (FileStream file = File.Create(Exe))
                app.CopyTo(file);
            File.Copy(Assembly.GetExecutingAssembly().Location, Uninstaller, true);

            MakeLink(StartMenu);
            if (desktopLink) MakeLink(Desktop);
            else File.Delete(Desktop);

            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startWithWindows) run.SetValue(RunName, "\"" + Exe + "\"");
                else run.DeleteValue(RunName, false);
            }
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                key.SetValue("DisplayIcon", Exe);
                key.SetValue("InstallLocation", Dir);
                key.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                key.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + new FileInfo(Uninstaller).Length) / 1024));
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }

        public static void Uninstall(bool deleteData)
        {
            CloseWidget();
            File.Delete(StartMenu);
            File.Delete(Desktop);
            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey)) run.DeleteValue(RunName, false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            File.Delete(Exe);
            if (deleteData && Directory.Exists(DataDir)) Directory.Delete(DataDir, true);

            // 실행 중인 자기 자신은 지울 수 없어서, 끝난 뒤에 이 파일과 빈 폴더만 지우게 한다.
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 4 127.0.0.1 >nul & del \"" + Uninstaller + "\" & rd \"" + Dir + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            });
        }

        /// <summary>실행 중인 위젯에 종료 신호를 보내고 끝나기를 기다린다.</summary>
        static void CloseWidget()
        {
            EventWaitHandle exit;
            if (EventWaitHandle.TryOpenExisting(@"Local\UsageWidget.Exit", out exit))
                using (exit) exit.Set();
            for (int i = 0; i < 50 && InUse(Exe); i++) Thread.Sleep(200);
            if (InUse(Exe)) throw new IOException("실행 중인 위젯을 종료하지 못했습니다. 위젯을 종료한 뒤 다시 시도하세요.");
        }

        static bool InUse(string path)
        {
            if (!File.Exists(path)) return false;
            try { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
            catch (IOException) { return true; }
        }

        static void MakeLink(string path)
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(type);
            // 이름에 한글이 있어도 되지만 저장 경로는 아스키로 만든 뒤 옮겨야 안전하다.
            string temporary = Path.Combine(Dir, "link.lnk");
            object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { temporary });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Exe });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Dir });
            linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { Exe + ",0" });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            File.Copy(temporary, path, true);
            File.Delete(temporary);
        }
    }

    class SetupWindow : Window
    {
        readonly StackPanel panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        readonly TextBlock heading = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 12) };
        readonly StackPanel options = new StackPanel();
        readonly Button go = MakeButton();
        readonly Button close = MakeButton();

        public SetupWindow(bool uninstall)
        {
            Title = Installer.AppName + (uninstall ? " 제거" : " 설치");
            BitmapDecoder icon;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                icon = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Icon = icon.Frames.First(f => f.PixelWidth == 32);
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            FontSize = 13;

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal };
            Image picture = new Image { Source = icon.Frames.First(f => f.PixelWidth == 256), Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0) };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            header.Children.Add(picture);
            header.Children.Add(heading);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            buttons.Children.Add(close);
            buttons.Children.Add(go);
            panel.Children.Add(header);
            panel.Children.Add(text);
            panel.Children.Add(options);
            panel.Children.Add(buttons);
            Content = panel;

            go.IsDefault = true;
            close.IsCancel = true;
            close.Content = "취소";
            close.Click += delegate { Close(); };
            heading.Text = Title;
            if (uninstall) AskUninstall();
            else AskInstall();
        }

        static Button MakeButton()
        {
            return new Button { MinWidth = 84, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0) };
        }

        static CheckBox MakeOption(string label, bool value)
        {
            return new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };
        }

        void AskInstall()
        {
            bool update = Installer.Installed;
            CheckBox desktop = MakeOption("바탕화면에 바로 가기 만들기", !update || Installer.HasDesktopLink);
            CheckBox startup = MakeOption("윈도우 시작 시 실행", update && Installer.StartsWithWindows);
            options.Children.Add(desktop);
            options.Children.Add(startup);
            text.Text = update
                ? "이미 설치되어 있습니다. 새 버전으로 바꿉니다. 설정과 로그인은 그대로 유지됩니다."
                : "클로드, 코덱스 등 LLM의 남은 한도를 바탕화면에 보여주는 위젯입니다. 현재 사용자에게만 설치하며 관리자 권한이 필요 없습니다.\n\n🔒 로그인 정보와 API 키는 이 PC에만 저장됩니다. 이 프로그램에는 서버가 없어 개발자에게도 전송되지 않습니다.";
            go.Content = update ? "업데이트" : "설치";
            go.Click += async delegate
            {
                bool link = desktop.IsChecked == true, start = startup.IsChecked == true;
                if (!await Run(delegate { Installer.Install(link, start); })) return;
                Process.Start(Installer.Exe);
                Finish("설치했습니다", "바탕화면 오른쪽 아래와 작업 표시줄 시계 왼쪽에 표시됩니다. 설정은 위젯의 톱니바퀴를 누르고, 위치는 더블클릭한 뒤 끌어서 바꿉니다.");
            };
        }

        void AskUninstall()
        {
            CheckBox data = MakeOption("설정, 로그인 정보, API 키도 삭제", false);
            options.Children.Add(data);
            text.Text = "이 PC에서 " + Installer.AppName + "을 제거합니다.";
            go.Content = "제거";
            go.Click += async delegate
            {
                bool deleteData = data.IsChecked == true;
                if (await Run(delegate { Installer.Uninstall(deleteData); }))
                    Finish("제거했습니다", deleteData ? "설정과 로그인 정보도 삭제했습니다." : "설정과 로그인 정보는 남겨 두었습니다.");
            };
        }

        async Task<bool> Run(Action work)
        {
            go.IsEnabled = close.IsEnabled = options.IsEnabled = false;
            string error = null;
            try { await RunSta(work); }
            catch (Exception e) { error = e.Message; }
            go.IsEnabled = close.IsEnabled = options.IsEnabled = true;
            if (error != null) text.Text = error;
            return error == null;
        }

        /// <summary>바로 가기를 만드는 COM 개체는 STA 스레드에서 써야 한다.</summary>
        static Task RunSta(Action work)
        {
            TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
            Thread thread = new Thread(delegate()
            {
                try { work(); done.SetResult(true); }
                catch (Exception e) { done.SetException(e); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return done.Task;
        }

        void Finish(string title, string body)
        {
            heading.Text = title;
            text.Text = body;
            options.Visibility = Visibility.Collapsed;
            go.Visibility = Visibility.Collapsed;
            close.Content = "닫기";
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Contains("/update"))
            {
                Installer.Update();
                return;
            }
            new Application().Run(new SetupWindow(args.Contains("/uninstall")));
        }
    }
}
