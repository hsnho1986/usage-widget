using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace UsageWidget
{
    using Map = Dictionary<string, object>;

    /// <summary>각 회사의 명령줄 도구에 묻는 서비스. 로그인 정보는 그 도구가 관리하고 위젯은 읽지 않는다.</summary>
    public abstract class CliSource : UsageSource
    {
        protected string LoginArgs;

        protected abstract string FindExe();

        protected virtual ProcessStartInfo StartInfo(string exe, string args)
        {
            return new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                WorkingDirectory = Settings.DataDir
            };
        }

        public override UsageResult Fetch()
        {
            string exe = FindExe();
            return exe == null
                ? UsageResult.Of(UsageStatus.NotInstalled, "전용 명령줄 도구(CLI)를 설치하면 표시됩니다")
                : Fetch(exe);
        }

        protected abstract UsageResult Fetch(string exe);

        public override void Login()
        {
            string exe = FindExe();
            if (exe == null) return;
            using (Process p = Process.Start(StartInfo(exe, LoginArgs))) p.WaitForExit();
        }

        protected static string Configured(string id)
        {
            string path;
            return Settings.Current.Paths.TryGetValue(id, out path) && File.Exists(path) ? path : null;
        }

        /// <summary>하위 폴더에서 가장 최근에 설치된 실행 파일을 찾는다.</summary>
        protected static string Newest(string root, string file)
        {
            if (!Directory.Exists(root)) return null;
            try
            {
                return Directory.GetFiles(root, file, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>
    /// Claude Code CLI의 get_usage 요청. 모델을 호출하지 않으므로 한도를 쓰지 않는다.
    /// 로그인은 위젯 전용 폴더에 따로 두어 데스크톱 앱이나 터미널의 로그인과 섞이지 않는다.
    /// </summary>
    public class ClaudeSource : CliSource
    {
        public ClaudeSource()
        {
            Id = "claude";
            Name = "Claude / Claude Code";
            Company = "Anthropic";
            Interval = TimeSpan.FromMinutes(2);
            ActivityDir = Home(".claude", "projects");
            LoginArgs = "auth login --claudeai";
            CreditsUrl = "https://claude.ai/settings/usage";
            HelpUrl = "https://code.claude.com/docs/en/setup";
        }

        protected override string FindExe()
        {
            string local = Home(".local", "bin", "claude.exe");
            return Configured(Id)
                ?? (File.Exists(local) ? local : null)
                ?? Cli.FindOnPath("claude")
                // 데스크톱 앱에 들어 있는 CLI. 앱이 업데이트되면 폴더가 바뀌므로 매번 찾는다.
                ?? Newest(LocalAppData("Claude-Data"), "claude.exe");
        }

        protected override ProcessStartInfo StartInfo(string exe, string args)
        {
            string config = Path.Combine(Settings.DataDir, "claude");
            Directory.CreateDirectory(config);
            ProcessStartInfo info = base.StartInfo(exe, args);
            info.WorkingDirectory = config;
            // 다른 클로드 세션이나 API 키 설정이 섞이면 구독 한도가 조회되지 않는다.
            List<string> inherited = info.EnvironmentVariables.Keys.Cast<string>()
                .Where(k => k.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                         || k.StartsWith("anthropic", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (string key in inherited) info.EnvironmentVariables.Remove(key);
            info.EnvironmentVariables["CLAUDE_CONFIG_DIR"] = config;
            // 한도 조회에 필요 없는 진단 정보와 오류 보고를 보내지 않게 한다.
            info.EnvironmentVariables["DISABLE_TELEMETRY"] = "1";
            info.EnvironmentVariables["DISABLE_ERROR_REPORTING"] = "1";
            return info;
        }

        protected override UsageResult Fetch(string exe)
        {
            ProcessStartInfo info = StartInfo(exe,
                "-p --input-format stream-json --output-format stream-json --verbose " +
                "--strict-mcp-config --no-session-persistence");
            Map reply = null;
            using (Cli cli = new Cli(info, 30000))
            {
                cli.Send("{\"type\":\"control_request\",\"request_id\":\"usage\"," +
                         "\"request\":{\"subtype\":\"get_usage\",\"skip_behaviors\":true}}");
                foreach (Map message in cli.Messages())
                {
                    if (Json.Str(message, "type") != "control_response") continue;
                    reply = Json.Obj(message, "response");
                    break;
                }
            }
            if (reply == null) return UsageResult.Of(UsageStatus.Failed, "응답이 없습니다");
            if (Json.Str(reply, "subtype") != "success")
                return UsageResult.Of(UsageStatus.Failed, Json.Str(reply, "error") ?? "조회하지 못했습니다");
            return Parse(Json.Obj(reply, "response"));
        }

        static UsageResult Parse(Map body)
        {
            if (!Json.Bool(body, "rate_limits_available")) return UsageResult.Of(UsageStatus.LoginRequired, null);
            Map limits = Json.Obj(body, "rate_limits");
            Map five = Json.Obj(limits, "five_hour"), week = Json.Obj(limits, "seven_day");
            return new UsageResult { Plan = Json.Str(body, "subscription_type") }
                .Add(Period.FiveHour, Json.Num(five, "utilization"), Json.Time(five, "resets_at"))
                .Add(Period.Weekly, Json.Num(week, "utilization"), Json.Time(week, "resets_at"))
                .Done();
        }
    }

    /// <summary>Codex CLI의 app-server에 account/rateLimits/read를 요청한다. 기존 코덱스 로그인을 그대로 쓴다.</summary>
    public class CodexSource : CliSource
    {
        public CodexSource()
        {
            Id = "codex";
            Name = "ChatGPT / Codex";
            Company = "OpenAI";
            Interval = TimeSpan.FromMinutes(2);
            ActiveInterval = TimeSpan.FromSeconds(15);
            ActivityDir = Home(".codex", "sessions");
            LoginArgs = "login";
            HelpUrl = "https://developers.openai.com/codex/cli";
        }

        protected override string FindExe()
        {
            string installed = LocalAppData("Programs", "OpenAI", "Codex", "bin", "codex.exe");
            return Configured(Id)
                ?? (File.Exists(installed) ? installed : null)
                ?? Cli.FindOnPath("codex")
                ?? Newest(LocalAppData("OpenAI", "Codex", "bin"), "codex.exe");
        }

        protected override UsageResult Fetch(string exe)
        {
            using (Cli cli = new Cli(StartInfo(exe, "app-server"), 30000))
            {
                cli.Send("{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":" +
                         "{\"name\":\"usage-widget\",\"title\":\"Usage Widget\",\"version\":\"1.0.0\"}}}");
                foreach (Map message in cli.Messages())
                {
                    double? id = Json.Num(message, "id");
                    if (id == null || message.ContainsKey("method")) continue;

                    Map error = Json.Obj(message, "error");
                    if (error != null)
                    {
                        string text = Json.Str(error, "message") ?? "조회하지 못했습니다";
                        bool needsLogin = text.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0
                                       || text.IndexOf("log in", StringComparison.OrdinalIgnoreCase) >= 0;
                        return UsageResult.Of(needsLogin ? UsageStatus.LoginRequired : UsageStatus.Failed, text);
                    }
                    if (id == 1)
                    {
                        cli.Send("{\"method\":\"initialized\"}");
                        cli.Send("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                    }
                    else if (id == 2)
                    {
                        return Parse(Json.Obj(message, "result"));
                    }
                }
            }
            return UsageResult.Of(UsageStatus.Failed, "응답이 없습니다");
        }

        static UsageResult Parse(Map body)
        {
            Map limits = Json.Obj(body, "rateLimits");
            UsageResult result = new UsageResult { Plan = Json.Str(limits, "planType") };
            // 요금제에 따라 순서나 개수가 다를 수 있어 이름이 아니라 기간으로 구분한다.
            foreach (string key in new[] { "primary", "secondary" })
            {
                Map window = Json.Obj(limits, key);
                double? minutes = Json.Num(window, "windowDurationMins");
                if (minutes == null) continue;
                Period period = minutes <= 1440 ? Period.FiveHour : minutes <= 10080 ? Period.Weekly : Period.Monthly;
                result.Add(period, Json.Num(window, "usedPercent"), Json.Time(window, "resetsAt"));
            }

            Map credits = Json.Obj(body, "rateLimitResetCredits");
            double? count = Json.Num(credits, "availableCount");
            if (count != null) result.ResetCredits = (int)count.Value;
            foreach (Map credit in Json.List(credits, "credits"))
            {
                DateTime? expires = Json.Time(credit, "expiresAt");
                if (Json.Str(credit, "status") == "available" && expires != null
                    && (result.ResetCreditExpiresUtc == null || expires < result.ResetCreditExpiresUtc))
                    result.ResetCreditExpiresUtc = expires;
            }
            return result.Done();
        }
    }

    /// <summary>Antigravity CLI의 공식 명령 agy usage --json (1.5.22 이상).</summary>
    public class GeminiSource : CliSource
    {
        public GeminiSource()
        {
            Id = "gemini";
            Name = "Gemini / Antigravity";
            Company = "Google";
            LoginArgs = "login";
            HelpUrl = "https://antigravity.google/docs/getting-started?tab=cli";
        }

        protected override string FindExe()
        {
            return Configured(Id) ?? Cli.FindOnPath("agy");
        }

        protected override UsageResult Fetch(string exe)
        {
            ProcessStartInfo info = StartInfo(exe, "usage --json");
            info.EnvironmentVariables["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            using (Cli cli = new Cli(info, 60000)) return Parse(Json.Parse(cli.ReadAll()));
        }

        static UsageResult Parse(Map root)
        {
            if (root == null) return UsageResult.Of(UsageStatus.LoginRequired, null);
            Map data = Json.Obj(Json.Obj(root, "command"), "data") ?? root;
            List<Map> groups = Json.List(data, "groups");
            // 안티그래비티는 Gemini와 Claude/GPT 한도를 따로 준다. 여기서는 Gemini 한도만 쓴다.
            Map group = groups.FirstOrDefault(g => Json.Text(g).IndexOf("gemini", StringComparison.OrdinalIgnoreCase) >= 0);

            UsageResult result = new UsageResult();
            foreach (Map bucket in Json.List(group, "buckets"))
            {
                double? left = Json.Num(bucket, "remaining_fraction") ?? Json.Num(bucket, "remainingFraction")
                    ?? Json.Num(Json.Obj(bucket, "remaining"), "remaining_fraction")
                    ?? Json.Num(Json.Obj(bucket, "remaining"), "remainingFraction");
                if (left == null || Json.Bool(bucket, "disabled")) continue;
                string kind = string.Join(" ", new[] { "bucket_id", "bucketId", "id", "window", "display_name", "displayName" }
                    .Select(k => Json.Str(bucket, k))).ToLowerInvariant();
                result.Add(kind.Contains("week") ? Period.Weekly : Period.FiveHour, (1 - left) * 100,
                    Json.Time(bucket, "reset_time") ?? Json.Time(bucket, "resetTime"));
            }
            return result.Done();
        }
    }

    /// <summary>Grok Build CLI의 grok usage --json. 현재 주간 한도 하나를 준다.</summary>
    public class GrokSource : CliSource
    {
        public GrokSource()
        {
            Id = "grok";
            Name = "Grok / Grok Build";
            Company = "xAI";
            LoginArgs = "login";
            HelpUrl = "https://docs.grok.com/build/overview";
        }

        protected override string FindExe()
        {
            string local = Home(".grok", "bin", "grok.exe");
            return Configured(Id) ?? Cli.FindOnPath("grok") ?? (File.Exists(local) ? local : null);
        }

        protected override UsageResult Fetch(string exe)
        {
            using (Cli cli = new Cli(StartInfo(exe, "usage --json"), 30000)) return Parse(Json.Parse(cli.ReadAll()));
        }

        static UsageResult Parse(Map root)
        {
            if (root == null) return UsageResult.Of(UsageStatus.LoginRequired, null);
            if (Json.Str(root, "status") != "ok") return UsageResult.Of(UsageStatus.Failed, "조회하지 못했습니다");
            Period period = Json.Str(root, "period") == "monthly" ? Period.Monthly : Period.Weekly;
            return new UsageResult { Plan = Json.Str(root, "plan") }
                .Add(period, Json.Num(root, "usedPercent"), Json.Time(root, "resetsAt"))
                .Done();
        }
    }

    /// <summary>GitHub Copilot CLI 서버의 account.getQuota. 코파일럿 한도는 월 단위다.</summary>
    public class CopilotSource : CliSource
    {
        public CopilotSource()
        {
            Id = "copilot";
            Name = "GitHub Copilot";
            Company = "GitHub";
            LoginArgs = "login";
            HelpUrl = "https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/install-copilot-cli";
        }

        protected override string FindExe()
        {
            return Configured(Id) ?? Cli.FindOnPath("copilot");
        }

        protected override UsageResult Fetch(string exe)
        {
            using (Cli cli = new Cli(StartInfo(exe, "--headless --no-auto-update --stdio"), 30000))
            {
                cli.SendFramed("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"account.getQuota\",\"params\":{}}");
                Map message;
                while ((message = cli.ReadFramed()) != null)
                {
                    if (Json.Num(message, "id") != 1 || message.ContainsKey("method")) continue;
                    return Json.Obj(message, "error") != null
                        ? UsageResult.Of(UsageStatus.LoginRequired, Json.Str(Json.Obj(message, "error"), "message"))
                        : Parse(Json.Obj(message, "result"));
                }
            }
            return UsageResult.Of(UsageStatus.Failed, "응답이 없습니다");
        }

        static UsageResult Parse(Map body)
        {
            Map premium = Json.Obj(Json.Obj(body, "quotaSnapshots"), "premium_interactions");
            double? left = Json.Bool(premium, "isUnlimitedEntitlement") ? 100 : Json.Num(premium, "remainingPercentage");
            return new UsageResult().Add(Period.Monthly, 100 - left, Json.Time(premium, "resetDate")).Done();
        }
    }
}
