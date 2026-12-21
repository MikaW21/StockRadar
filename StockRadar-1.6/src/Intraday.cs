using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace StockRadar
{
    public sealed class TimedPrice
    {
        public DateTime Time;
        public double Price;
    }

    // 仅在后台请求选中股票的分钟线。分时缺失时保留已收到的逐笔快照。
    public static class Intraday
    {
        const int MaxBytes = 192 * 1024;
        [DataContract]
        sealed class Envelope
        {
            [DataMember(Name = "code", IsRequired = true)] public int Code { get; set; }
            [DataMember(Name = "data", IsRequired = true)] public Dictionary<string, SymbolData> Stocks { get; set; }
        }
        [DataContract]
        sealed class SymbolData
        {
            [DataMember(Name = "data", IsRequired = true)] public MinuteData Minutes { get; set; }
        }
        [DataContract]
        sealed class MinuteData
        {
            [DataMember(Name = "date", IsRequired = true)] public string Date { get; set; }
            [DataMember(Name = "data", IsRequired = true)] public string[] Rows { get; set; }
        }
        public static List<TimedPrice> Fetch(string symbol, DateTime quoteTime)
        {
            var empty = new List<TimedPrice>();
            if (symbol == null || !Regex.IsMatch(symbol, @"\A(?:sh|sz|bj)[0-9]{6}\z") || quoteTime == DateTime.MinValue)
                return empty;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(
                    "https://web.ifzq.gtimg.cn/appstock/app/minute/query?code=" + symbol);
                req.Timeout = 6000;
                req.ReadWriteTimeout = 5000;
                req.UserAgent = "StockRadar/1.6";
                req.AllowAutoRedirect = false;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var response = (HttpWebResponse)req.GetResponse())
                using (var input = response.GetResponseStream())
                using (var buffer = new MemoryStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK || input == null) return empty;
                    byte[] chunk = new byte[4096];
                    int count;
                    while ((count = input.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        if (buffer.Length + count > MaxBytes) return empty;
                        buffer.Write(chunk, 0, count);
                    }
                    return Parse(buffer.ToArray(), symbol, quoteTime);
                }
            }
            catch (WebException ex) { if (ex.Response != null) ex.Response.Dispose(); }
            catch (IOException) { }
            return empty;
        }

        internal static List<TimedPrice> Parse(byte[] bytes, string symbol, DateTime quoteTime)
        {
            var result = new List<TimedPrice>();
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes || symbol == null) return result;
            Envelope reply;
            try
            {
                var settings = new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true, MaxItemsInObjectGraph = 2048 };
                var parser = new DataContractJsonSerializer(typeof(Envelope), settings);
                using (var stream = new MemoryStream(bytes, false)) reply = (Envelope)parser.ReadObject(stream);
            }
            catch (SerializationException) { return result; }
            catch (XmlException) { return result; }
            catch (FormatException) { return result; }
            catch (ArgumentException) { return result; }
            SymbolData stock;
            if (reply == null || reply.Code != 0 || reply.Stocks == null ||
                !reply.Stocks.TryGetValue(symbol, out stock) || stock == null || stock.Minutes == null ||
                stock.Minutes.Rows == null || stock.Minutes.Date != quoteTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture))
                return result;

            var series = new SortedDictionary<DateTime,double>();
            foreach (var row in stock.Minutes.Rows)
            {
                if (string.IsNullOrEmpty(row)) continue;
                string[] fields = row.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                DateTime time;
                double price;
                if (fields.Length < 2 || !DateTime.TryParseExact(stock.Minutes.Date + fields[0], "yyyyMMddHHmm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out time) || time > quoteTime) continue;
                int minute = time.Hour * 60 + time.Minute;
                if (minute < 570 || (minute > 690 && minute < 780) || minute > 930) continue;
                if (!double.TryParse(fields[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price) ||
                    !(price > 0) || double.IsInfinity(price)) continue;
                series[time] = price;
            }
            foreach (var item in series) result.Add(new TimedPrice { Time = item.Key, Price = item.Value });
            return result;
        }
    }
}
