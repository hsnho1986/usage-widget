using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageWidget
{
    using Map = Dictionary<string, object>;

    /// <summary>JSON을 주고받는 CLI 프로세스. 제한 시간이 지나면 종료시킨다.</summary>
    public sealed class Cli : IDisposable
    {
        readonly Process process;
        readonly Timer deadline;
        bool started;

        public Cli(ProcessStartInfo info, int timeoutMs)
        {
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            process = Process.Start(info);
            process.ErrorDataReceived += delegate { };
            process.BeginErrorReadLine();
            deadline = new Timer(delegate { Kill(); }, null, timeoutMs, Timeout.Infinite);
        }

        void Write(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            process.StandardInput.BaseStream.Flush();
        }

        /// <summary>
        /// 한 줄에 JSON 하나를 보낸다. 콘솔 코드페이지가 UTF-8이면 StandardInput이 만들어질 때 BOM이 먼저
        /// 나가므로, 첫 줄을 비워 BOM이 JSON 앞에 붙지 않게 한다.
        /// </summary>
        public void Send(string json)
        {
            Write((started ? "" : "\n") + json + "\n");
            started = true;
        }

        public IEnumerable<Map> Messages()
        {
            string line;
            while ((line = process.StandardOutput.ReadLine()) != null)
            {
                Map message = Json.Parse(line);
                if (message != null) yield return message;
            }
        }

        /// <summary>Content-Length 머리글이 붙는 JSON-RPC 형식으로 보낸다.</summary>
        public void SendFramed(string json)
        {
            Write("Content-Length: " + Encoding.UTF8.GetByteCount(json) + "\r\n\r\n" + json);
        }

        public Map ReadFramed()
        {
            Stream stream = process.StandardOutput.BaseStream;
            int length = -1;
            while (true)
            {
                StringBuilder header = new StringBuilder();
                int b;
                while ((b = stream.ReadByte()) != '\n')
                {
                    if (b < 0) return null;
                    if (b != '\r') header.Append((char)b);
                }
                if (header.Length == 0 && length >= 0) break;
                if (header.ToString().StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(header.ToString().Substring(15), out length);
            }
            byte[] body = new byte[length];
            for (int read = 0; read < length;)
            {
                int n = stream.Read(body, read, length - read);
                if (n <= 0) return null;
                read += n;
            }
            return Json.Parse(Encoding.UTF8.GetString(body)) ?? new Map();
        }

        /// <summary>입력 없이 끝까지 실행한 출력.</summary>
        public string ReadAll()
        {
            process.StandardInput.Close();
            return process.StandardOutput.ReadToEnd();
        }

        void Kill()
        {
            try
            {
                if (process.HasExited) return;
                // .cmd로 설치된 도구는 실제 프로그램이 자식 프로세스라서 함께 끝낸다.
                ProcessStartInfo info = new ProcessStartInfo("taskkill.exe", "/T /F /PID " + process.Id);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                using (Process p = Process.Start(info)) p.WaitForExit(5000);
            }
            catch (Exception) { /* 이미 끝난 프로세스 */ }
        }

        public void Dispose()
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(2000)) Kill();
            }
            catch (Exception) { Kill(); }
            deadline.Dispose();
            process.Dispose();
        }

        /// <summary>PATH에서 찾는다. 위젯을 켠 뒤에 설치한 도구도 찾도록 저장된 PATH까지 본다.</summary>
        public static string FindOnPath(string name)
        {
            string paths = Environment.GetEnvironmentVariable("PATH") + ";"
                         + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) + ";"
                         + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine);
            foreach (string dir in paths.Split(';').Select(d => d.Trim().Trim('"')).Where(d => d.Length > 0).Distinct())
            {
                foreach (string extension in new[] { ".exe", ".cmd" })
                {
                    try
                    {
                        string full = Path.Combine(dir, name + extension);
                        if (File.Exists(full)) return full;
                    }
                    catch (ArgumentException) { /* PATH에 잘못된 항목이 있는 경우 */ }
                }
            }
            return null;
        }
    }

    public static class Json
    {
        public static Map Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return new JavaScriptSerializer().DeserializeObject(text) as Map; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public static string Text(object value) { return new JavaScriptSerializer().Serialize(value); }

        static object Get(Map map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        public static Map Obj(Map map, string key) { return Get(map, key) as Map; }

        public static string Str(Map map, string key) { return Get(map, key) as string; }

        public static List<Map> List(Map map, string key)
        {
            IEnumerable items = Get(map, key) as object[];
            return items == null ? new List<Map>() : items.OfType<Map>().ToList();
        }

        public static bool Bool(Map map, string key)
        {
            object value = Get(map, key);
            return value is bool && (bool)value;
        }

        /// <summary>숫자, 숫자로 된 문자열, "8%" 같은 문자열을 받는다.</summary>
        public static double? Num(Map map, string key)
        {
            object value = Get(map, key);
            if (value is int || value is long || value is decimal || value is double)
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            string text = value as string;
            double parsed;
            if (text != null && double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float,
                                                CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return null;
        }

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static DateTime? UnixMs(double? ms)
        {
            return ms == null ? (DateTime?)null : Epoch.AddMilliseconds(ms.Value);
        }

        /// <summary>ISO 8601 문자열과 유닉스 초를 모두 받는다.</summary>
        public static DateTime? Time(Map map, string key)
        {
            double? seconds = Num(map, key);
            if (seconds != null) return Epoch.AddSeconds(seconds.Value);
            DateTimeOffset parsed;
            if (DateTimeOffset.TryParse(Str(map, key), CultureInfo.InvariantCulture,
                                        DateTimeStyles.AssumeUniversal, out parsed))
                return parsed.UtcDateTime;
            return null;
        }
    }
}
