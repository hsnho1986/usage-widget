using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace UsageWidget
{
    /// <summary>
    /// 깃허브 최신 릴리스에서 새 설치 파일을 받아 실행한다. 사용자 PC에서 자동으로 실행되는 파일이므로
    /// 배포자의 개인 키로 서명된 것만 쓴다. 깃허브 계정이 뚫려도 서명이 없으면 설치되지 않는다.
    /// </summary>
    static class Updater
    {
        public static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version;

        static readonly string BaseUrl = Environment.GetEnvironmentVariable("USAGE_WIDGET_UPDATE_URL")
            ?? (BuildInfo.Repo == "" ? "" : "https://github.com/" + BuildInfo.Repo + "/releases/latest/download/");

        /// <summary>배포 주소가 정해진 빌드이고, 설치 프로그램으로 설치된 경우에만 업데이트한다.</summary>
        public static bool Enabled
        {
            get
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                return BaseUrl != "" && BuildInfo.PublicKey != "" && File.Exists(Path.Combine(dir, "Uninstall.exe"));
            }
        }

        /// <summary>새 버전이 있으면 설치 프로그램을 시작하고 true. 곧 설치 프로그램이 위젯을 닫고 다시 켠다.</summary>
        public static Task<bool> Run() { return Task.Run(() => Check()); }

        static bool Check()
        {
            Dictionary<string, object> info = Json.Parse(System.Text.Encoding.UTF8.GetString(Download("update.json")));
            Version offered;
            if (!Version.TryParse(Json.Str(info, "version"), out offered)) throw new InvalidDataException("업데이트 정보를 읽지 못했습니다");
            if (Normalize(offered) <= Normalize(Current)) return false;

            byte[] setup = Download("UsageWidget-Setup.exe");
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(BuildInfo.PublicKey);
                if (!rsa.VerifyData(setup, "SHA256", Convert.FromBase64String(Json.Str(info, "signature") ?? "")))
                    throw new InvalidDataException("서명이 맞지 않아 업데이트를 설치하지 않았습니다");
            }

            string dir = Path.Combine(Settings.DataDir, "update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "UsageWidget-Setup.exe");
            File.WriteAllBytes(file, setup);
            // update.json의 버전은 서명되지 않으므로, 서명된 파일 안의 버전으로 구버전 되돌리기를 막는다.
            if (AssemblyName.GetAssemblyName(file).Version <= Current) throw new InvalidDataException("더 새로운 버전이 아닙니다");

            Process.Start(new ProcessStartInfo(file, "/update") { UseShellExecute = false });
            return true;
        }

        static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        static byte[] Download(string name)
        {
            using (WebClient client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "usage-widget";
                return client.DownloadData(BaseUrl + name);
            }
        }
    }
}
