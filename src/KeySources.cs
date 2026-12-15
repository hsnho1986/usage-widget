using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace UsageWidget
{
    using Map = Dictionary<string, object>;

    /// <summary>사용자가 넣은 API 키로 그 회사 서버에 직접 묻는 서비스.</summary>
    public abstract class KeySource : UsageSource
    {
        protected string[] Urls;

        protected KeySource() { UsesKey = true; }

        public override UsageResult Fetch()
        {
            string key = KeyStore.Get(Id);
            if (key == null) return UsageResult.Of(UsageStatus.KeyRequired, null);

            UsageResult result = null;
            foreach (string url in Urls)
            {
                int status;
                Map body = Json.Parse(HttpGet(url, key, out status));
                result = status == 401 || status == 403
                    ? UsageResult.Of(UsageStatus.KeyRequired, "API 키가 맞지 않습니다")
                    : body == null ? UsageResult.Of(UsageStatus.Failed, "서버 오류 (" + status + ")")
                    : Parse(body);
                if (result.Status != UsageStatus.KeyRequired) return result;
            }
            return result;
        }

        protected abstract UsageResult Parse(Map body);

        static string HttpGet(string url, string key, out int status)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = request.ReadWriteTimeout = 20000;
            request.Accept = "application/json";
            request.UserAgent = "usage-widget";
            request.AllowAutoRedirect = false; // 키가 다른 주소로 넘어가지 않게 한다
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
            HttpWebResponse response;
            try { response = (HttpWebResponse)request.GetResponse(); }
            catch (WebException e)
            {
                response = e.Response as HttpWebResponse;
                if (response == null) throw new IOException("서버에 연결하지 못했습니다", e);
            }
            using (response)
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                status = (int)response.StatusCode;
                return reader.ReadToEnd();
            }
        }
    }

    /// <summary>Z.ai GLM Coding Plan. 공식 문서에 없는 주소라 예고 없이 바뀔 수 있다.</summary>
    public class GlmSource : KeySource
    {
        public GlmSource()
        {
            Id = "glm";
            Name = "GLM / Z.ai";
            Company = "Z.ai";
            HelpUrl = "https://z.ai/manage-apikey/apikey-list";
            Urls = new[] { "https://api.z.ai/api/monitor/usage/quota/limit" };
        }

        protected override UsageResult Parse(Map body)
        {
            if (Json.Num(body, "code") == 401) return UsageResult.Of(UsageStatus.KeyRequired, "API 키가 맞지 않습니다");
            Map data = Json.Obj(body, "data");
            UsageResult result = new UsageResult { Plan = Json.Str(data, "planName") ?? Json.Str(data, "level") };
            foreach (Map limit in Json.List(data, "limits"))
            {
                string type = Json.Str(limit, "type");
                if (type != "TOKENS_LIMIT" && type != "CREDIT_LIMIT") continue;
                double? unit = Json.Num(limit, "unit"), number = Json.Num(limit, "number");
                double minutes = (number ?? 0) * (unit == 1 ? 1440 : unit == 3 ? 60 : unit == 5 ? 1 : unit == 6 ? 10080 : 0);
                if (minutes <= 0) continue;
                Period period = minutes <= 1440 ? Period.FiveHour : minutes <= 10080 ? Period.Weekly : Period.Monthly;
                double? resetMs = Json.Num(limit, "nextResetTime");
                result.Add(period, Json.Num(limit, "percentage"), Json.UnixMs(resetMs));
            }
            return result.Done();
        }
    }

    /// <summary>Kimi Code. 공식 문서에 없는 주소라 예고 없이 바뀔 수 있다.</summary>
    public class KimiSource : KeySource
    {
        public KimiSource()
        {
            Id = "kimi";
            Name = "Kimi / Kimi Code";
            Company = "Kimi";
            HelpUrl = "https://www.kimi.com/code/console";
            // 중국 계정과 해외 계정의 서버가 다르다. 첫 서버가 키를 거절하면 다음 서버에 묻는다.
            Urls = new[] { "https://api.kimi.com/coding/v1/usages", "https://api.kimi.ai/coding/v1/usages" };
        }

        protected override UsageResult Parse(Map body)
        {
            UsageResult result = new UsageResult();
            Map pools = Json.Obj(body, "usages");
            AddPool(result, Period.FiveHour, Json.Obj(pools, "limit_5h"));
            AddPool(result, Period.Weekly, Json.Obj(pools, "limit_7d"));
            AddPool(result, Period.Monthly, Json.Obj(pools, "limit_month_total"));

            // 이전 응답 형식: 개수로 주는 경우
            foreach (Map limit in Json.List(body, "limits"))
            {
                Map window = Json.Obj(limit, "window");
                if (Json.Num(window, "duration") == 300 && Json.Str(window, "timeUnit") == "TIME_UNIT_MINUTE")
                    AddCount(result, Period.FiveHour, Json.Obj(limit, "detail"));
            }
            AddCount(result, Period.Weekly, Json.Obj(body, "usage"));
            return result.Done();
        }

        static void AddPool(UsageResult result, Period period, Map pool)
        {
            result.Add(period, Json.Num(pool, "used_ratio") * 100, Json.Time(pool, "reset_time"));
        }

        static void AddCount(UsageResult result, Period period, Map detail)
        {
            double? limit = Json.Num(detail, "limit"), left = Json.Num(detail, "remaining");
            double? used = Json.Num(detail, "used") ?? limit - left;
            if (limit > 0) result.Add(period, used / limit * 100, Json.Time(detail, "resetTime"));
        }
    }

    /// <summary>MiniMax M Plan. 공식 문서에 있는 remains_percent 주소를 쓴다.</summary>
    public class MiniMaxSource : KeySource
    {
        public MiniMaxSource()
        {
            Id = "minimax";
            Name = "MiniMax";
            Company = "MiniMax";
            HelpUrl = "https://platform.minimax.io/console/plan";
            Urls = new[] { "https://api.minimax.io/backend/account/token_plan/remains_percent" };
        }

        protected override UsageResult Parse(Map body)
        {
            double? code = Json.Num(Json.Obj(body, "base_resp"), "status_code");
            if (code == 1016 || code == 1003) return UsageResult.Of(UsageStatus.KeyRequired, "API 키가 맞지 않습니다");
            UsageResult result = new UsageResult();
            foreach (Map model in Json.List(body, "model_remains"))
            {
                // status 3은 해당 기간에 한도가 없다는 뜻이다.
                if (Json.Num(model, "current_interval_status") != 3)
                    result.Add(Period.FiveHour, Json.Num(model, "current_interval_used_percent"),
                        Json.UnixMs(Json.Num(model, "end_time")));
                if (Json.Num(model, "current_weekly_status") != 3)
                    result.Add(Period.Weekly, Json.Num(model, "current_weekly_used_percent"),
                        Json.UnixMs(Json.Num(model, "weekly_end_time")));
            }
            return result.Done();
        }
    }
}
