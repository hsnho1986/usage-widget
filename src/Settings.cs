using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace UsageWidget
{
    /// <summary>데이터 폴더의 JSON 파일 하나를 읽고 쓴다.</summary>
    static class JsonFile
    {
        public static T Load<T>(string name) where T : class, new()
        {
            try
            {
                string path = Path.Combine(Settings.DataDir, name);
                if (File.Exists(path))
                    return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path)) ?? new T();
            }
            catch (Exception) { /* 파일이 깨졌으면 기본값으로 시작한다 */ }
            return new T();
        }

        public static void Save(string name, object value)
        {
            Directory.CreateDirectory(Settings.DataDir);
            File.WriteAllText(Path.Combine(Settings.DataDir, name),
                new JavaScriptSerializer().Serialize(value), new UTF8Encoding(false));
        }
    }

    public class Settings
    {
        public double? Left { get; set; }
        public double? Top { get; set; }
        /// <summary>바탕화면에 위젯을 보일지. 작업 표시줄과 둘 중 하나는 항상 켜져 있다.</summary>
        public bool ShowOnDesktop { get; set; }
        /// <summary>작업 표시줄에 마크와 막대를 보일지.</summary>
        public bool ShowInTaskbar { get; set; }
        /// <summary>배경의 투명도(%). 글자와 막대는 항상 또렷하게 둔다.</summary>
        public int Transparency { get; set; }
        /// <summary>표시할 서비스. 선택한 순서가 곧 표시 순서다.</summary>
        public List<string> Visible { get; set; }
        /// <summary>자동으로 찾지 못할 때만 settings.json에 "서비스 ID": "실행 파일 경로"로 적는다.</summary>
        public Dictionary<string, string> Paths { get; set; }

        /// <summary>마지막으로 실행한 버전. 업데이트 직후인지 알아내는 데 쓴다.</summary>
        public string LastVersion { get; set; }

        public const int MaxTransparency = 90; // 완전히 투명하면 마우스로 잡을 수 없다

        public Settings()
        {
            ShowOnDesktop = true;
            ShowInTaskbar = true;
            Paths = new Dictionary<string, string>();
        }

        public static readonly string DataDir =
            Environment.GetEnvironmentVariable("USAGE_WIDGET_HOME") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".usage-widget");

        public static readonly Settings Current = Load();

        static Settings Load()
        {
            Directory.CreateDirectory(DataDir);
            Settings s = JsonFile.Load<Settings>("settings.json");
            s.Paths = s.Paths ?? new Dictionary<string, string>();
            s.Visible = s.Visible ?? new List<string> { "claude", "codex" };
            if (!s.ShowInTaskbar) s.ShowOnDesktop = true;
            s.Transparency = Math.Max(0, Math.Min(MaxTransparency, s.Transparency));
            return s;
        }

        public void Save()
        {
            try { JsonFile.Save("settings.json", this); }
            catch (IOException) { /* 저장 실패는 위젯 동작에 영향이 없다 */ }
            catch (UnauthorizedAccessException) { }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "UsageWidget";

        public static bool RunAtStartup
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(RunName) != null;
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(RunName, "\"" + Assembly.GetExecutingAssembly().Location + "\"");
                    else key.DeleteValue(RunName, false);
                }
            }
        }
    }

    /// <summary>서비스별 마지막 조회 결과.</summary>
    static class StateStore
    {
        static readonly Dictionary<string, ServiceState> states =
            JsonFile.Load<Dictionary<string, ServiceState>>("state.json");

        public static ServiceState Get(string id)
        {
            ServiceState state;
            if (!states.TryGetValue(id, out state) || state == null) states[id] = state = new ServiceState();
            return state;
        }

        public static void Save()
        {
            try { JsonFile.Save("state.json", states); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>API 키 보관. 윈도우 계정으로 암호화해서 다른 사용자나 다른 PC에서는 풀 수 없다.</summary>
    static class KeyStore
    {
        const string File = "keys.json";

        public static string Get(string id)
        {
            string stored;
            if (!JsonFile.Load<Dictionary<string, string>>(File).TryGetValue(id, out stored)) return null;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(
                    Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }

        /// <summary>빈 값을 넣으면 지운다.</summary>
        public static void Set(string id, string key)
        {
            Dictionary<string, string> keys = JsonFile.Load<Dictionary<string, string>>(File);
            if (string.IsNullOrWhiteSpace(key)) keys.Remove(id);
            else
                keys[id] = Convert.ToBase64String(ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
            JsonFile.Save(File, keys);
        }
    }
}
