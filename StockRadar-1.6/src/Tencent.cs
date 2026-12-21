using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;

namespace StockRadar
{
    public sealed class QuoteSnapshot
    {
        public string Symbol, Name;
        // 腾讯返回的北京时间，保留原始时区语义，不转换为本机时区。
        public DateTime Time;
        public double Price, PreviousClose, Change;
        public double High = double.NaN, Low = double.NaN, VolumeRatio = double.NaN;
    }

    public static class Tencent
    {
        const string Endpoint = "https://qt.gtimg.cn/q=";
        const int MaxBytes = 256 * 1024;
        const int MaxSymbols = 60;
        static readonly Encoding Gbk = Encoding.GetEncoding(936,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        // 六位代码只能确定市场和品类范围，实际存在性还需核对响应中的市场、代码和证券类别。
        public static bool TrySymbol(string input, out string symbol)
        {
            symbol = null;
            if (input == null) return false;
            string raw = input.Trim().ToLowerInvariant();
            if (raw.Length != 6 && raw.Length != 8) return false;
            string code = raw.Substring(raw.Length - 6);
            int n = 0;
            foreach (char ch in code)
            {
                if (ch < '0' || ch > '9') return false;
                n = n * 10 + (ch - '0');
            }
            string market;
            switch (n / 1000)
            {
                case 600: case 601: case 603: case 605: case 688: market = "sh"; break;
                case 920: market = "bj"; break;
                default:
                    if ((n >= 1 && n <= 999) || (n >= 1200 && n <= 4999) ||
                        (n >= 300000 && n <= 309799)) market = "sz";
                    else return false;
                    break;
            }
            if (raw.Length == 8 && raw.Substring(0, 2) != market) return false;
            symbol = market + code;
            return true;
        }

        static List<string> Normalize(IEnumerable<string> input)
        {
            if (input == null) throw new ArgumentNullException("input");
            var result = new List<string>();
            foreach (string item in input)
            {
                string symbol;
                if (!TrySymbol(item, out symbol)) throw new ArgumentException("请输入沪深北 A 股代码。");
                if (result.Contains(symbol)) continue;
                if (result.Count >= MaxSymbols) throw new ArgumentException("单次最多查询 60 只股票。");
                result.Add(symbol);
            }
            return result;
        }

        // 同步请求仅在工作线程上运行。保留系统代理和证书验证，不跟随重定向。
        public static List<QuoteSnapshot> Fetch(IEnumerable<string> symbols)
        {
            var requested = Normalize(symbols);
            if (requested.Count == 0) return new List<QuoteSnapshot>();
            // 旧版编译器生成的程序可能沿用 SSL3/TLS1.0 兼容设置，升级为 TLS 1.2。
            if (ServicePointManager.SecurityProtocol == (SecurityProtocolType.Ssl3 | SecurityProtocolType.Tls))
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(Endpoint + string.Join(",", requested));
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.AllowAutoRedirect = false;
            request.Timeout = 8000;
            request.ReadWriteTimeout = 5000;
            request.UserAgent = "StockRadar/1.6";
            using (var response = Open(request))
            {
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > MaxBytes)
                    throw new InvalidDataException("腾讯行情响应异常。");
                using (var source = response.GetResponseStream())
                using (var data = new MemoryStream())
                {
                    if (source == null) throw new InvalidDataException("腾讯行情响应为空。");
                    var chunk = new byte[8192];
                    int count;
                    while ((count = source.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        if (data.Length + count > MaxBytes) throw new InvalidDataException("腾讯行情响应过大。");
                        data.Write(chunk, 0, count);
                    }
                    return Parse(Gbk.GetString(data.GetBuffer(), 0, (int)data.Length), requested);
                }
            }
        }

        static HttpWebResponse Open(HttpWebRequest request)
        {
            try { return (HttpWebResponse)request.GetResponse(); }
            catch (WebException ex)
            {
                if (ex.Response != null) ex.Response.Dispose();
                throw;
            }
        }

        static double Number(string raw)
        {
            double value;
            if (!double.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out value) || double.IsInfinity(value)) return double.NaN;
            return value;
        }

        static bool IsStock(string symbol, string[] f)
        {
            if (f.Length < 62 || f[2] != symbol.Substring(2)) return false;
            string market = symbol.Substring(0, 2);
            string type = f[61].Trim();
            if (market == "bj") return f[0] == "62" && (type == "GP" || type == "GP-A");
            if (market == "sh") return f[0] == "1" && (type == "GP-A" || type == "GP-A-KCB");
            return f[0] == "51" && (type == "GP-A" || type == "GP-A-CYB");
        }

        static QuoteSnapshot ReadQuote(string symbol, string[] f)
        {
            if (!IsStock(symbol, f)) return null;
            string name = f[1].Trim();
            if (name.Length < 1 || name.Length > 32 || name.IndexOfAny(new[] { '"', '<', '>', '\\' }) >= 0) return null;
            foreach (char ch in name) if (char.IsControl(ch)) return null;
            DateTime time;
            if (!DateTime.TryParseExact(f[30], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                return null;
            double price = Number(f[3]), previous = Number(f[4]), change = Number(f[32]);
            if (!(price > 0 && previous > 0) || double.IsNaN(change)) return null;
            // 若字段发生错位，宁可丢弃，也不把明显不相符的涨跌幅用于预警。
            if (Math.Abs((price / previous - 1) * 100 - change) > 0.02) return null;
            double high = Number(f[33]), low = Number(f[34]), ratio = Number(f[49]);
            if (!(high > 0 || low > 0) && !(Number(f[6]) > 0)) return null;
            if ((high > 0 && high < price) || (low > 0 && low > price)) return null;
            return new QuoteSnapshot {
                Symbol = symbol, Name = name, Time = time,
                Price = price, PreviousClose = previous, Change = change,
                High = high > 0 ? high : double.NaN,
                Low = low > 0 ? low : double.NaN,
                VolumeRatio = ratio >= 0 ? ratio : double.NaN
            };
        }

        // 只解析请求列表对应的 v_shXXXXXX="..."; 文本赋值，不执行返回内容。
        public static List<QuoteSnapshot> Parse(string gbkDecodedText, IEnumerable<string> requested)
        {
            var result = new List<QuoteSnapshot>();
            var order = Normalize(requested);
            if (string.IsNullOrWhiteSpace(gbkDecodedText)) return result;
            if (gbkDecodedText.Length > MaxBytes) throw new InvalidDataException("腾讯行情响应过大。");
            var records = new Dictionary<string, QuoteSnapshot>(StringComparer.Ordinal);
            foreach (string part in gbkDecodedText.Split(';'))
            {
                string row = part.Trim();
                if (row.Length < 14 || row.Length > 8192 || !row.StartsWith("v_", StringComparison.Ordinal) ||
                    row[10] != '=' || row[11] != '"' || row[row.Length - 1] != '"') continue;
                string symbol = row.Substring(2, 8);
                if (!order.Contains(symbol)) continue;
                var quote = ReadQuote(symbol, row.Substring(12, row.Length - 13).Split('~'));
                if (quote == null) continue;
                QuoteSnapshot last;
                if (!records.TryGetValue(symbol, out last) || quote.Time > last.Time) records[symbol] = quote;
            }
            foreach (string symbol in order)
                if (records.ContainsKey(symbol)) result.Add(records[symbol]);
            return result;
        }
    }
}
