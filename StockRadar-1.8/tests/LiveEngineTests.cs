using System;
using System.Collections.Generic;
using System.Linq;

namespace StockRadar
{
    internal static class LiveEngineTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 18, 10, 0, 0);
        private const string Code = "sz000001";

        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("LiveEngine: " + name);
        }

        private static QuoteSnapshot Quote(int seconds, double price = 10, double volume = 1)
        {
            return new QuoteSnapshot
            {
                Symbol = Code, Name = "示例", Price = price, PreviousClose = 10,
                Change = Math.Round((price - 10) * 10, 2), Time = Start.AddSeconds(seconds),
                VolumeRatio = volume, High = Math.Max(10, price), Low = Math.Min(10, price)
            };
        }

        private sealed class Fixture
        {
            public readonly LiveEngine Engine = new LiveEngine();
            public readonly Stock Stock = new Stock { Symbol = Code, Code = "000001" };
            public readonly List<Rule> Rules = new StockRadar.Engine().Rules;
            public List<Signal> Push(QuoteSnapshot q, bool scope = true, int lag = 0)
            {
                return Engine.Apply(new List<Stock> { Stock }, Rules, new List<QuoteSnapshot> { q },
                    q.Time.AddSeconds(lag), s => scope);
            }
        }

        private static void TestTime()
        {
            var day = Start.Date;
            Check(!LiveEngine.InSession(day.AddHours(9)) && LiveEngine.InSession(day.AddMinutes(570)), "open");
            Check(!LiveEngine.InSession(day.AddHours(12)) && LiveEngine.InSession(day.AddHours(13)), "lunch");
            Check(!LiveEngine.InSession(day.AddHours(15).AddSeconds(1)), "close");
            Check(!LiveEngine.InSession(Start.AddDays(1)) && !LiveEngine.InSession(Start.AddDays(2)), "weekend");
            var f = new Fixture();
            Check(f.Push(Quote(0, 11, 4)).Count == 0, "first snapshot");
            Check(LiveEngine.Fresh(f.Stock, Start.AddSeconds(90)) && !LiveEngine.Fresh(f.Stock, Start.AddSeconds(91)), "age");
            Check(!LiveEngine.Fresh(f.Stock, Start.AddSeconds(-1)), "future");
            Check(!LiveEngine.Fresh(f.Stock, Start.AddDays(1)), "next day");
            Check(f.Push(Quote(20, 10, 1)).Count == 0, "below");
            Check(f.Push(Quote(30, 11, 4), true, 91).Count == 0 && double.IsNaN(f.Stock.Delta), "stale");
            Check(f.Push(Quote(31, 11, 4)).Count == 0, "stale recovery");
            f.Push(Quote(32));
            Check(f.Push(Quote(123, 11, 4)).Count == 0, "gap");
            f.Push(Quote(124));
            Check(f.Push(Quote(126, 11, 4), true, -1).Count == 0 && f.Stock.Unavailable && f.Stock.Price == 10, "future rejection");
            Check(f.Push(Quote(127, 11, 4)).Count == 0, "future recovery");
            Check(f.Push(Quote(21600, 11, 4)).Count == 0 && !LiveEngine.Fresh(f.Stock, Start.AddHours(6)), "after hours");
            Check(f.Push(Quote(86400 * 3, 11, 4)).Count == 0 && f.Stock.Samples.Count == 1, "session rollover");
        }

        private static void TestHistory()
        {
            var f = new Fixture();
            f.Push(Quote(0));
            var rows = new List<TimedPrice>();
            foreach (int sec in new[] { -120, -59, -86400, 0, 50, -59, -121 })
                rows.Add(new TimedPrice { Time = Start.AddSeconds(sec), Price = 9 });
            rows.Add(new TimedPrice { Time = Start.AddMinutes(-20), Price = double.NaN });
            rows.Add(new TimedPrice { Time = Start.AddMinutes(-21), Price = -1 });
            LiveEngine.MergeHistory(f.Stock, rows);
            Check(f.Stock.Points.SequenceEqual(new[] { 9.0, 9.0, 9.0, 10.0 }) && f.Stock.Samples.Count == 4, "merge");
            Check(f.Stock.Samples.Last().Time == Start, "current snapshot wins");
            for (int i = 1; i < 5; i++)
            {
                f.Push(Quote(i * 5));
                f.Push(Quote(i * 5, 12, 4));
                Check(double.IsNaN(f.Stock.Delta) && f.Stock.Price == 10, "duplicate or historical data in speed");
            }
            var alert = f.Push(Quote(25, 10.2));
            Check(alert.Count == 1 && alert[0].Kind == f.Rules[0].Name && f.Stock.Delta == 2, "price rise");
            Check(f.Push(Quote(30, 9.8)).Single().Kind == f.Rules[1].Name, "price drop");
            Check(alert[0].Price == 10.2 && alert[0].Time == Start.AddSeconds(25), "signal snapshot");
            f.Engine.Reset();
            Check(double.IsNaN(f.Stock.Delta) && f.Push(Quote(31, 11, 4)).Count == 0, "reset");
        }

        private static void TestScope()
        {
            var f = new Fixture();
            f.Push(Quote(0));
            Check(f.Push(Quote(1, 10, 3), false).Count == 0, "outside scope");
            f.Push(Quote(2));
            Check(f.Push(Quote(3, 10, 3)).Single().Kind == f.Rules[2].Name, "scope cooldown");
            f.Push(Quote(4));
            Check(f.Push(Quote(62, 10, 3)).Count == 0, "cooldown");
            Check(f.Push(Quote(65, 10, 3)).Count == 0, "repeated condition");
            f.Push(Quote(67));
            Check(f.Push(Quote(69, 10, 3)).Count == 1, "reentry");
            f = new Fixture();
            f.Push(Quote(0));
            Check(f.Push(Quote(1, 10, double.NaN)).Count == 0 && double.IsNaN(f.Stock.VolumeRatio), "no ratio");
            Check(f.Push(Quote(2, 10, 4)).Count == 0, "ratio recovery");
            Check(f.Push(Quote(3, 10.5)).Single().Kind == f.Rules[3].Name, "breakout");
            Check(f.Push(Quote(2, 11)).Count == 0 && f.Stock.Price == 10.5, "out of order");
            f.Push(Quote(4));
            f.Engine.Apply(new List<Stock> { f.Stock }, f.Rules, null, Start.AddSeconds(5), null);
            Check(f.Stock.Unavailable && f.Stock.QuoteTime == Start.AddSeconds(4) && f.Stock.Price == 10, "retain quote on failure");
            Check(f.Push(Quote(6, 11, 4)).Count == 0 && !f.Stock.Unavailable, "network recovery");
        }

        public static void Run()
        {
            TestTime();
            TestHistory();
            TestScope();
            Console.WriteLine("StockRadar LiveEngine tests passed.");
        }
    }
}
