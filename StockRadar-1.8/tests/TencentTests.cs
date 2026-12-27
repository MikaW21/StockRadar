using System;
using System.IO;
using System.Linq;

namespace StockRadar
{
    internal static class TencentTests
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Tencent: " + message);
        }

        // 这些为离线测试构造的字段，无需外部行情。
        static string Row(string symbol, int replace = -1, string replacement = "")
        {
            string[] f = new string[62];
            string market = symbol.Substring(0, 2);
            f[0] = market == "sh" ? "1" : market == "sz" ? "51" : "62";
            f[1] = "测试股票"; f[2] = symbol.Substring(2);
            f[3] = "10.25"; f[4] = "10.00"; f[6] = "5000";
            f[30] = "20261218145539"; f[32] = "2.50"; f[33] = "10.50"; f[34] = "9.90";
            f[49] = "1.26";
            f[61] = market == "bj" ? "GP" : "GP-A";
            if (replace >= 0) f[replace] = replacement;
            return "v_" + symbol + "=\"" + string.Join("~", f) + "\";\r\n";
        }

        public static void Run()
        {
            string normalized;
            foreach (string code in new[] { "sh600519", "sh601012", "sh603000", "sh605001", "sh688981",
                "sz000001", "sz001200", "sz002594", "sz003001", "sz300750", "sz301001", "bj920001" })
            {
                Check(Tencent.TrySymbol(code.Substring(2), out normalized) && normalized == code, code);
                Check(Tencent.TrySymbol(" " + code.ToUpperInvariant() + " ", out normalized) && normalized == code, code);
            }
            foreach (string bad in new[] { null, "", "000000", "990001", "sh000001", "sz600519", "bj000001",
                "510300", "399001", "159919", "900901", "200001", "689009", "001001", "309800",
                "６００５１９", "sh600519,sz000001", "600519&", "1", "600519.x" })
                Check(!Tencent.TrySymbol(bad, out normalized), "accepted " + bad);
            Check(Tencent.Fetch(new string[0]).Count == 0, "empty request");
            bool refused = false;
            try { Tencent.Fetch(Enumerable.Range(600001, 61).Select(n => n.ToString())); }
            catch (ArgumentException) { refused = true; }
            Check(refused, "batch limit");

            var request = new[] { "sh600519", "sz000001", "bj920001", "sz000001", "sh688981", "sz300750" };
            string text = Row("sh603000") + Row("bj920001", 49, "") + Row("sz000001", 49, "-1") +
                Row("sh600519", 30, "20261218145920") + Row("sh600519") + Row("sh688981", 61, "GP-A-KCB") +
                Row("sz300750", 61, "GP-A-CYB");
            var parsed = Tencent.Parse(text, request);
            Check(parsed.Select(q => q.Symbol).SequenceEqual(request.Distinct()), "wrong set or order");
            var quote = parsed[0];
            Check(quote.Time == new DateTime(2026, 12, 18, 14, 59, 20) &&
                quote.Time.Kind == DateTimeKind.Unspecified, "timestamp or duplicate");
            Check(quote.Name == "测试股票" && quote.Price == 10.25 && quote.PreviousClose == 10 &&
                quote.Change == 2.5 && quote.High == 10.5 && quote.Low == 9.9 && quote.VolumeRatio == 1.26, "fields");
            Check(double.IsNaN(parsed[1].VolumeRatio) && double.IsNaN(parsed[2].VolumeRatio), "missing ratios");

            const string stock = "sh600519";
            foreach (string bad in new[] { null, "v_pv_none_match=\"1\";", "<html></html>",
                "v_sh600519=\"1~测试股票~600519\";", Row(stock, 0, "51"), Row(stock, 1, ""),
                Row(stock, 2, "600000"), Row(stock, 3, "0"), Row(stock, 3, "NaN"),
                Row(stock, 4, "0"), Row(stock, 30, "20260231143000"), Row(stock, 32, "55.00"),
                Row(stock, 33, "10.10"), Row(stock, 34, "20.00"), Row(stock, 61, "ETF"),
                Row(stock, 61, "ZS"), Row(stock, 6, "0").Replace("10.50~9.90", "0.00~0.00") })
                Check(Tencent.Parse(bad, request).Count == 0, "invalid response");
            refused = false;
            try { Tencent.Parse(new string(' ', 1) + new string('x', 262144), request); }
            catch (InvalidDataException) { refused = true; }
            Check(refused, "response size");
            Console.WriteLine("StockRadar Tencent offline tests passed.");
        }

        // 仅显式调用才访问网络。休市时保留服务器的最后报价日期。
        public static void Live()
        {
            var symbols = new[] { "sh600000", "sh600519", "sh688981", "sz000001", "sz300750", "bj920001" };
            var quotes = Tencent.Fetch(symbols);
            foreach (var quote in quotes)
                Console.WriteLine("{0} {1} {2:yyyy-MM-dd HH:mm:ss} {3:F2} {4:F2}%", quote.Symbol,
                    quote.Name, quote.Time, quote.Price, quote.Change);
            Check(quotes.Count > 0 && quotes.All(q => symbols.Contains(q.Symbol) &&
                q.Price > 0 && q.PreviousClose > 0 && !q.Name.Contains("\uFFFD")), "live data unavailable");
            Console.WriteLine("StockRadar Tencent live test passed ({0}/{1}).", quotes.Count, symbols.Length);
        }
    }
}
