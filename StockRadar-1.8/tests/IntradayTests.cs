using System;
using System.Text;
namespace StockRadar
{
    internal static class IntradayTests
    {
        public static void Run()
        {
            var time = new DateTime(2026,12,18,13,20,0);
            var payload = Encoding.UTF8.GetBytes(@"{""code"":0,""data"":{""sz000001"":{""data"":{""date"":""20261218"",""data"":[""0931 12.3 990"",""1130 12.0 200"",""0931 12.5 1000"",""1230 13.2"",""1300 abc"",""1302 12.9"",""1310 -5"",""1321 14""]}}}}");
            var series = Intraday.Parse(payload,"sz000001",time);
            if (series.Count != 3 || series[0].Price != 12.5 || series[2].Time.Minute != 2 ||
                Intraday.Parse(payload,"sz000001",time.AddDays(1)).Count != 0 ||
                Intraday.Parse(payload,"sh600036",time).Count != 0 ||
                Intraday.Parse(Encoding.UTF8.GetBytes("not json"),"sz000001",time).Count != 0)
                throw new Exception("Intraday filtering failed");
            Console.WriteLine("Intraday tests passed.");
        }
    }
}
