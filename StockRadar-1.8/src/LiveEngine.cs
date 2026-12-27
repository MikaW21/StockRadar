using System;
using System.Collections.Generic;
using System.Linq;

namespace StockRadar
{
    // 所有时间均按北京时间传入。实时规则只读取连续的新快照，分时历史只作展示。
    public sealed class LiveEngine
    {
        private const int MaxAgeSeconds = 90;
        private static readonly string[] Labels = {
            "近 5 次报价更新上涨", "近 5 次报价更新下跌", "量比达到", "较昨收上涨"
        };
        private sealed class State
        {
            public readonly Queue<double> Prices = new Queue<double>(6);
            public readonly bool?[] Active = new bool?[4];
            public readonly DateTime[] LastAlert = new DateTime[4];
            public DateTime LastUpdate;

            public void BreakContinuity()
            {
                Prices.Clear();
                Array.Clear(Active, 0, Active.Length);
                LastUpdate = DateTime.MinValue;
            }
        }

        private readonly Dictionary<Stock, State> states = new Dictionary<Stock, State>();

        public void Reset()
        {
            foreach (var entry in states)
            {
                entry.Key.Delta = double.NaN;
                entry.Value.BreakContinuity();
            }
        }

        public static bool InSession(DateTime now)
        {
            if (now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday) return false;
            var t = now.TimeOfDay;
            return (t >= new TimeSpan(9, 30, 0) && t <= new TimeSpan(11, 30, 0))
                || (t >= new TimeSpan(13, 0, 0) && t <= new TimeSpan(15, 0, 0));
        }

        public static bool Fresh(Stock stock, DateTime now)
        {
            return stock != null && !stock.Unavailable && IsPrice(stock.Price)
                && stock.QuoteTime.Date == now.Date && InSession(now) && InSession(stock.QuoteTime)
                && stock.QuoteTime <= now && (now - stock.QuoteTime).TotalSeconds <= MaxAgeSeconds;
        }

        private static bool IsPrice(double value)
        {
            return value > 0 && !double.IsInfinity(value);
        }

        // 同一分钟优先保留较晚的采样点，最后一条始终使用当前报价。
        public static void MergeHistory(Stock stock, List<TimedPrice> history)
        {
            if (stock == null || stock.QuoteTime == DateTime.MinValue || !IsPrice(stock.Price)) return;
            var points = new SortedDictionary<int, TimedPrice>();
            var stream = history == null ? stock.Samples : history.Concat(stock.Samples);
            foreach (var row in stream)
            {
                if (row == null || row.Time.Date != stock.QuoteTime.Date || row.Time > stock.QuoteTime ||
                    !IsPrice(row.Price)) continue;
                int key = row.Time.Hour * 60 + row.Time.Minute;
                TimedPrice other;
                if (!points.TryGetValue(key, out other) || row.Time >= other.Time) points[key] = row;
            }
            points[stock.QuoteTime.Hour * 60 + stock.QuoteTime.Minute] =
                new TimedPrice { Time = stock.QuoteTime, Price = stock.Price };
            stock.Samples.Clear();
            stock.Samples.AddRange(points.Values);
            stock.Points.Clear();
            foreach (var point in stock.Samples) stock.Points.Add(point.Price);
        }

        public List<Signal> Apply(List<Stock> stocks, List<Rule> rules, List<QuoteSnapshot> quotes,
            DateTime now, Predicate<Stock> inScope)
        {
            var latest = new Dictionary<string, QuoteSnapshot>(StringComparer.OrdinalIgnoreCase);
            if (quotes != null)
            {
                foreach (var q in quotes)
                {
                    if (q == null || string.IsNullOrEmpty(q.Symbol) || q.Time == DateTime.MinValue || q.Time > now
                        || !IsPrice(q.Price) || !IsPrice(q.PreviousClose)
                        || double.IsNaN(q.Change) || double.IsInfinity(q.Change)) continue;
                    QuoteSnapshot prior;
                    if (!latest.TryGetValue(q.Symbol, out prior) || q.Time > prior.Time) latest[q.Symbol] = q;
                }
            }
            foreach (var removed in states.Keys.Except(stocks).ToArray()) states.Remove(removed);
            var signals = new List<Signal>();
            foreach (Stock s in stocks)
            {
                State state;
                if (!states.TryGetValue(s, out state)) states.Add(s, state = new State());
                QuoteSnapshot q;
                if (s.Symbol == null || !latest.TryGetValue(s.Symbol, out q) || q.Time < s.QuoteTime)
                {
                    s.Unavailable = true;
                    s.Delta = double.NaN;
                    state.BreakContinuity();
                    continue;
                }
                s.Unavailable = false;
                DateTime previousTime = s.QuoteTime;
                if (q.Time > previousTime)
                {
                    s.QuoteTime = q.Time;
                    if (!string.IsNullOrWhiteSpace(q.Name)) s.Name = q.Name;
                    s.Price = q.Price;
                    s.PreviousClose = q.PreviousClose;
                    s.High = IsPrice(q.High) ? q.High : double.NaN;
                    s.Low = IsPrice(q.Low) ? q.Low : double.NaN;
                    s.Change = q.Change;
                    s.VolumeRatio = q.VolumeRatio >= 0 && !double.IsInfinity(q.VolumeRatio) ? q.VolumeRatio : double.NaN;
                    MergeHistory(s, null);
                }
                if (!Fresh(s, now))
                {
                    s.Delta = double.NaN;
                    state.BreakContinuity();
                    continue;
                }
                if (q.Time == previousTime) continue;
                if (q.Time.Date != previousTime.Date || (q.Time - previousTime).TotalSeconds > MaxAgeSeconds
                    || now < state.LastUpdate || (now - state.LastUpdate).TotalSeconds > MaxAgeSeconds)
                    state.BreakContinuity();
                state.LastUpdate = now;
                state.Prices.Enqueue(s.Price);
                if (state.Prices.Count > 6) state.Prices.Dequeue();
                s.Delta = state.Prices.Count == 6 ? Math.Round((s.Price / state.Prices.Peek() - 1) * 100, 2) : double.NaN;
                Evaluate(s, state, rules, now, inScope == null || inScope(s), signals);
            }
            return signals;
        }

        private static void Evaluate(Stock s, State state, List<Rule> rules, DateTime now, bool monitored,
            List<Signal> signals)
        {
            double[] values = { s.Delta, -s.Delta, s.VolumeRatio, s.Change };
            for (int i = 0; i < Math.Min(values.Length, rules.Count); i++)
            {
                Rule rule = rules[i];
                double value = values[i];
                if (double.IsNaN(value))
                {
                    // 涨速需累积完整五次变化，量比缺失则下次重新建立基线。
                    state.Active[i] = i < 2 ? (bool?)false : null;
                    continue;
                }
                bool active = rule.Enabled && value >= rule.Threshold;
                bool crossed = active && state.Active[i] == false;
                state.Active[i] = active;
                if (!monitored || !crossed || (now - state.LastAlert[i]).TotalSeconds < 60) continue;
                state.LastAlert[i] = now;
                signals.Add(new Signal
                {
                    Stock = s, Time = s.QuoteTime, Kind = rule.Name, Price = s.Price, Change = s.Change,
                    Detail = string.Format("{0} {1:F2}{2}，阈值 {3:0.##}{2}", Labels[i], value, rule.Unit, rule.Threshold)
                });
            }
        }
    }
}
