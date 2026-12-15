using System;
using System.Collections.Generic;
using System.Linq;

namespace UsageWidget
{
    public enum Period { FiveHour, Weekly, Monthly }

    /// <summary>한도 하나(5시간, 주간, 월간)의 상태.</summary>
    public class LimitWindow
    {
        public Period Period { get; set; }
        public double UsedPercent { get; set; }
        public DateTime? ResetsAtUtc { get; set; }

        public int RemainingPercent()
        {
            return (int)Math.Max(0, Math.Min(100, 100 - Math.Round(UsedPercent)));
        }

        public string Label()
        {
            return Period == Period.FiveHour ? "5시간" : Period == Period.Weekly ? "주간" : "월간";
        }
    }

    public enum UsageStatus { Ok, LoginRequired, KeyRequired, NotInstalled, Failed }

    public class UsageResult
    {
        public UsageStatus Status { get; set; }
        public string Plan { get; set; }
        public List<LimitWindow> Windows { get; set; }
        /// <summary>보유한 초기화권 개수. 알려 주지 않는 서비스는 null.</summary>
        public int? ResetCredits { get; set; }
        public DateTime? ResetCreditExpiresUtc { get; set; }
        public string Error { get; set; }

        public UsageResult() { Windows = new List<LimitWindow>(); }

        public static UsageResult Of(UsageStatus status, string error)
        {
            return new UsageResult { Status = status, Error = error };
        }

        public UsageResult Add(Period period, double? usedPercent, DateTime? resetsAtUtc)
        {
            if (usedPercent != null && Windows.All(w => w.Period != period))
                Windows.Add(new LimitWindow
                {
                    Period = period,
                    UsedPercent = Math.Max(0, Math.Min(100, usedPercent.Value)),
                    ResetsAtUtc = resetsAtUtc
                });
            return this;
        }

        /// <summary>기간 순으로 정리한다. 읽을 수 있는 한도가 하나도 없으면 실패로 바꾼다.</summary>
        public UsageResult Done()
        {
            if (Windows.Count == 0) return Of(UsageStatus.Failed, "한도 정보가 없습니다");
            Windows = Windows.OrderBy(w => w.Period).ToList();
            return this;
        }
    }

    /// <summary>마지막으로 성공한 조회와 깜짝 초기화 기록. 위젯을 껐다 켜도 이어진다.</summary>
    public class ServiceState
    {
        public UsageResult Last { get; set; }
        public DateTime LastUtc { get; set; }
        public string Notice { get; set; }
        public DateTime NoticeUtc { get; set; }
    }

    /// <summary>
    /// 예정된 시각보다 먼저 사용량이 줄었는지 본다. 업체가 이 사실을 따로 알려 주지 않으므로
    /// 직전 조회와 비교해서 추정하며, 시각은 두 조회 사이로 좁힌 값이다.
    /// </summary>
    public static class ResetDetector
    {
        static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(2);
        static readonly TimeSpan PreciseGap = TimeSpan.FromMinutes(15);

        public static string Detect(UsageResult before, DateTime beforeUtc, UsageResult after, DateTime nowUtc)
        {
            if (before == null || before.Plan != after.Plan) return null; // 요금제나 계정이 바뀐 경우

            List<string> periods = new List<string>();
            foreach (LimitWindow now in after.Windows)
            {
                LimitWindow old = before.Windows.FirstOrDefault(w => w.Period == now.Period);
                if (old == null || old.ResetsAtUtc == null) continue;
                bool early = nowUtc < old.ResetsAtUtc.Value - ClockSlack;
                bool dropped = old.UsedPercent - now.UsedPercent >= 2 && now.UsedPercent <= old.UsedPercent / 2;
                if (early && dropped) periods.Add(now.Label());
            }
            if (periods.Count == 0) return null;

            string subject = string.Join("·", periods) + " 한도가 ";
            string when = When(beforeUtc, nowUtc);
            bool usedCredit = before.ResetCredits != null && after.ResetCredits != null
                           && after.ResetCredits < before.ResetCredits;
            return usedCredit
                ? "초기화권을 써서 " + subject + when + " 초기화되었어요"
                : subject + when + " 깜짝 초기화되었어요!";
        }

        static string When(DateTime beforeUtc, DateTime nowUtc)
        {
            DateTime from = beforeUtc.ToLocalTime(), to = nowUtc.ToLocalTime();
            if (nowUtc - beforeUtc <= PreciseGap) return to.ToString("M월 d일 HH:mm") + "쯤";
            return from.ToString("M월 d일 HH:mm") + "~"
                 + to.ToString(from.Date == to.Date ? "HH:mm" : "M월 d일 HH:mm") + " 사이에";
        }
    }
}
