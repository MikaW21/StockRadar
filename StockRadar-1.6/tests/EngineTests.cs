using System;
using System.Collections.Generic;
using StockRadar;

internal static class EngineTests
{
    private static readonly DateTime Start = new DateTime(2026, 12, 18, 9, 30, 0);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void VerifyPrice(Stock s, int points)
    {
        Check(s.Points.Count == points && s.Points[points - 1] == s.Price, "History mismatch");
        Check(s.Low > 0 && s.Low <= s.Price && s.High >= s.Price, "Invalid price range");
        Check(s.Change == Math.Round((s.Price / s.PreviousClose - 1) * 100, 2), "Change mismatch");
        Check(s.Delta == Math.Round((s.Price / s.Points[points - 6] - 1) * 100, 2), "Delta mismatch");
        Check(s.VolumeRatio > 0, "Invalid volume ratio");
    }

    private static void TestInitial()
    {
        var engine = new Engine();
        Check(engine.Stocks.Count == 30, "Stock count");
        Check(engine.Stocks.FindAll(s => s.Watched).Count == 8, "Watch count");
        var codes = new HashSet<string>();
        foreach (Stock stock in engine.Stocks)
        {
            Check(stock.Code.Length == 6 && codes.Add(stock.Code), "Duplicate code");
            VerifyPrice(stock, 60);
        }
    }

    private static void TestManual()
    {
        foreach (double threshold in new [] { 0.1, 1.5, 10.0 })
        {
            var engine = new Engine();
            var s = engine.Stocks[0];
            for (int i = 0; i < engine.Rules.Count; i++)
            {
                Rule rule = engine.Rules[i];
                rule.Threshold = i == 3 && threshold == 10.0 ? 20.0 : threshold;
                rule.Enabled = false;
                var price = s.Price;
                Check(engine.Trigger(s, i, Start).Count == 0 && price == s.Price, "Disabled manual rule");
                rule.Enabled = true;
                var result = engine.Trigger(s, i, Start);
                Check(result.Count == 1 && result[0].Kind == rule.Name, "Unexpected manual signal");
                var first = result[0];
                Check(first.Time == Start && first.Stock == s && first.Price == s.Price && first.Change == s.Change, "Signal snapshot");
                var value = new[] { s.Delta, -s.Delta, s.VolumeRatio, s.Change }[i];
                Check(value >= rule.Threshold, "Threshold not reached");
                var snapshot = first.Price;
                Check(engine.Trigger(s, i, Start).Count == 1, "Manual cooldown bypass");
                Check(first.Price == snapshot, "Changed historical signal price");
            }
        }
    }

    private static void TestAutomatic()
    {
        var engine = new Engine();
        var replay = new Engine();
        var previous = new Dictionary<string, DateTime>();
        int watched = 0, total = 0;
        for (int tick = 1; tick <= 1800; tick++)
        {
            DateTime now = Start.AddSeconds(2 * tick);
            List<Signal> events = engine.Tick(now);
            List<Signal> repeat = replay.Tick(now);
            Check(events.Count == repeat.Count, "Non-deterministic event count");
            for (int i = 0; i < events.Count; i++)
            {
                var signal = events[i];
                Check(signal.Kind == repeat[i].Kind && signal.Stock.Code == repeat[i].Stock.Code && signal.Price == repeat[i].Price, "Non-deterministic event");
                Check(signal.Time == now && signal.Price == signal.Stock.Price, "Bad event snapshot");
                string key = signal.Stock.Code + signal.Kind;
                if (previous.ContainsKey(key)) Check((now - previous[key]).TotalSeconds >= 60, "Cooldown ignored");
                previous[key] = now;
                total++;
                if (signal.Stock.Watched) watched++;
            }
            foreach (Stock s in engine.Stocks) VerifyPrice(s, Math.Min(60 + tick, 120));
        }
        Check(watched >= 80 && watched <= 180 && total > watched, "Simulation cadence");
        Console.WriteLine("One simulated hour: {0} alerts, {1} on watchlist", total, watched);
        foreach (Rule rule in engine.Rules) rule.Enabled = false;
        for (int i = 0; i < 100; i++)
            Check(engine.Tick(Start.AddHours(1).AddSeconds(i * 2)).Count == 0, "Disabled automatic rule");
    }

    private static void TestCooldownAndReentry()
    {
        var engine = new Engine();
        var s = engine.Stocks[0];
        engine.Trigger(s, 3, Start);
        var rule = engine.Rules[3];
        // 通过移开再恢复阈值制造可重复的条件跃迁。
        for (int i = 1; i <= 32; i++)
        {
            rule.Threshold = (i % 2 == 1) ? 20 : 0.1;
            var matches = engine.Tick(Start.AddSeconds(i * 2)).FindAll(q => q.Stock == s && q.Kind == rule.Name);
            Check(matches.Count == (i == 30 ? 1 : 0), "Incorrect cooldown at tick " + i);
        }
        Check(!engine.Tick(Start.AddSeconds(128)).Exists(q => q.Stock == s && q.Kind == rule.Name), "Persistent condition repeated");
    }

    private static void TestScopeChanges()
    {
        var engine = new Engine();
        var watched = engine.Stocks[0];
        var outside = engine.Stocks[9];
        foreach (var rule in engine.Rules) rule.Enabled = false;
        engine.Tick(Start);
        var volume = engine.Rules[2];
        volume.Threshold = 0.1;
        volume.Enabled = true;
        var first = engine.Tick(Start.AddSeconds(2), s => s == watched);
        Check(first.Count == 1 && first[0].Stock == watched, "Wrong initial scope");
        Check(engine.Tick(Start.AddSeconds(4)).Count == 0, "Scope change repeated an old event");
        volume.Enabled = false;
        engine.Tick(Start.AddSeconds(6));
        volume.Enabled = true;
        var next = engine.Tick(Start.AddSeconds(8), s => s == watched || s == outside);
        Check(next.Count == 1 && next[0].Stock == outside, "Out-of-scope event started cooldown");
    }

    public static void Main()
    {
        TestInitial();
        TestManual();
        TestAutomatic();
        TestCooldownAndReentry();
        TestScopeChanges();
        Console.WriteLine("StockRadar Engine tests passed.");
    }
}
