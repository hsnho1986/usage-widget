using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UsageWidget
{
    /// <summary>한도를 조회할 수 있는 서비스 하나.</summary>
    public abstract class UsageSource
    {
        public string Id;
        public string Name;
        /// <summary>로그인과 조회 요청을 받는 회사. 안내 문구에 쓴다.</summary>
        public string Company;
        /// <summary>초기화권이 있지만 개수를 알려 주지 않는 서비스에서, 직접 확인할 수 있는 공식 페이지.</summary>
        public string CreditsUrl;
        /// <summary>평소 조회 간격.</summary>
        public TimeSpan Interval = TimeSpan.FromMinutes(5);
        /// <summary>사용 중일 때의 최소 조회 간격. ActivityDir이 있을 때만 쓴다.</summary>
        public TimeSpan ActiveInterval = TimeSpan.FromMinutes(1);
        /// <summary>이 폴더에 기록이 쌓이면 사용 중으로 본다.</summary>
        public string ActivityDir;
        /// <summary>설치 방법이나 API 키 발급 페이지.</summary>
        public string HelpUrl;
        public bool UsesKey;

        public abstract UsageResult Fetch();

        /// <summary>로그인 창을 띄우고 사용자가 끝낼 때까지 기다린다.</summary>
        public virtual void Login() { }

        protected static string Home(params string[] parts)
        {
            return Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }
                .Concat(parts).ToArray());
        }

        protected static string LocalAppData(params string[] parts)
        {
            return Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }
                .Concat(parts).ToArray());
        }

        public static readonly UsageSource[] All =
        {
            new ClaudeSource(), new CodexSource(), new GeminiSource(), new GrokSource(),
            new CopilotSource(), new GlmSource(), new KimiSource(), new MiniMaxSource()
        };
    }
}
