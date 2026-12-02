// 余额续航：用最近几天的实际消耗估算当前余额还能用多久。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BalancePet
{
    internal sealed class RunwayInfo
    {
        public bool HasData;
        public double Days;
        public double Average;
        public int SampleDays;
        public double Balance;
        public string Currency = "CNY";
        public DateTime EndDate;
        public string Note = "";
        public ProviderState Provider;
    }

    internal static class RunwayCalculator
    {
        public static RunwayInfo Compute(Snapshot data, int windowDays)
        {
            RunwayInfo info = new RunwayInfo();
            if (data == null) return info;
            ProviderState primary = data.Primary;
            if (primary == null) return info;
            info.Provider = primary;
            info.Currency = string.IsNullOrEmpty(primary.Currency) ? "CNY" : primary.Currency;
            if (!primary.Balance.HasValue || primary.Balance.Value <= 0) return info;
            info.Balance = primary.Balance.Value;
            if (windowDays < 1) windowDays = 7;
            if (windowDays > 30) windowDays = 30;

            Dictionary<string, double> usageByDay = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (DayUsage item in data.History)
            {
                if (item != null && !string.IsNullOrEmpty(item.Day)) usageByDay[item.Day] = item.Usage;
            }
            DateTime today = DataService.BeijingNow().Date;
            double sum = 0;
            int count = 0;
            for (int offset = 1; offset <= windowDays; offset++)
            {
                string key = today.AddDays(-offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                double value;
                if (usageByDay.TryGetValue(key, out value))
                {
                    sum += value;
                    count++;
                }
            }
            if (count == 0 && primary.TodayUsage.HasValue && primary.TodayUsage.Value > 0)
            {
                sum = primary.TodayUsage.Value;
                count = 1;
                info.Note = "按今日用量估算";
            }
            if (count == 0 || sum <= 0)
            {
                info.Note = "还没有足够的用量记录；多用几天后再看会更准";
                return info;
            }
            info.SampleDays = count;
            info.Average = sum / count;
            info.Days = info.Balance / info.Average;
            if (info.Days < 0) info.Days = 0;
            info.EndDate = today.AddDays(info.Days);
            info.HasData = true;
            if (string.IsNullOrEmpty(info.Note))
            {
                info.Note = "按近 " + windowDays.ToString(CultureInfo.InvariantCulture)
                    + " 天中有记录的 " + count.ToString(CultureInfo.InvariantCulture) + " 天估算";
            }
            return info;
        }
    }
}
