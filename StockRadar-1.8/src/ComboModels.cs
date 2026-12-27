using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace StockRadar
{
    public partial class MarketRule
    {
        public string Title {get;set;}
        public string Combo {get;set;}
        public string Begin {get;set;}
        public string End {get;set;}
        public bool SkipBJ {get;set;}
    }

    // The engine validates the serialized conditions again before saving the draft.
    public sealed class ComboCondition
    {
        public string Kind {get;set;}
        public int N {get;set;}
        public double Value {get;set;}
    }

    internal sealed class ConditionChoice
    {
        public readonly string Kind, Label, Unit;
        public readonly int MinDays, MaxDays, Days;
        public readonly double Min, Max, Start;
        public ConditionChoice(string kind,string label,int days=0,int minDays=0,int maxDays=0,
            string unit="",double start=0,double min=0,double max=0)
        {
            Kind=kind; Label=label; Days=days; MinDays=minDays; MaxDays=maxDays;
            Unit=unit; Start=start; Min=min; Max=max;
        }
        internal static readonly ConditionChoice[] Items={
            new ConditionChoice("cross","日线上穿均线",20,2,250),
            new ConditionChoice("above","股价高于均线",20,2,250),
            new ConditionChoice("below","股价低于均线",20,2,250),
            new ConditionChoice("volume","累计量 ≥ 前",5,2,60,"倍",1.5,.01,100),
            new ConditionChoice("gain","涨跌幅 ≥",unit:"%",start:2,min:-100,max:1000),
            new ConditionChoice("limit","涨跌幅 ≤",unit:"%",start:5,min:-100,max:1000),
            new ConditionChoice("net","主力净流入 ≥",unit:"万元",start:3000,min:.01,max:10000000),
            new ConditionChoice("amount","成交额 ≥",unit:"万元",start:5000,min:.01,max:10000000),
            new ConditionChoice("break","突破前期最高价",20,2,250),
            new ConditionChoice("macd","MACD 日线金叉"),
            new ConditionChoice("kd","KD 底背离",20,5,120),
            new ConditionChoice("price","股价 ≥",unit:"元",start:5,min:.01,max:1000000),
            new ConditionChoice("ceiling","股价 ≤",unit:"元",start:50,min:.01,max:1000000)
        };
        internal ComboCondition Default(){return new ComboCondition{Kind=Kind,N=Days,Value=Start};}
        internal bool Check(ComboCondition c)
        {
            return (Days==0 || (c.N>=MinDays && c.N<=MaxDays)) &&
                (Unit=="" || (c.Value>=Min && c.Value<=Max));
        }
        internal static ComboCondition[] Decode(string raw)
        {
            if(string.IsNullOrEmpty(raw)||raw.Length>4096) return null;
            try
            {
                var rows=new JavaScriptSerializer().Deserialize<ComboCondition[]>(raw);
                if(rows==null || rows.Length<1 || rows.Length>8) return null;
                foreach(var c in rows)
                    if(c==null || !Items.Any(o=>o.Kind==c.Kind && o.Check(c))) return null;
                return rows;
            }
            catch(ArgumentException){return null;}
            catch(InvalidOperationException){return null;}
            catch(FormatException){return null;}
            catch(OverflowException){return null;}
        }
        internal static bool ValidTimes(string a,string b)
        {
            if(string.IsNullOrEmpty(a)&&string.IsNullOrEmpty(b)) return true;
            DateTime from,to;
            return DateTime.TryParseExact(a,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out from) &&
                DateTime.TryParseExact(b,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out to) &&
                from<=to && from.TimeOfDay>=TimeSpan.FromMinutes(570) && to.TimeOfDay<=TimeSpan.FromHours(15) &&
                (from.TimeOfDay<=TimeSpan.FromMinutes(690) || to.TimeOfDay>=TimeSpan.FromHours(13));
        }
        internal static string Codes(string text)
        {
            if(string.IsNullOrWhiteSpace(text)) return "";
            var codes=Regex.Split(text.Trim(),@"[，,、;；\s]+").Where(x=>x.Length>0).Distinct().ToArray();
            if(codes.Length==0 || codes.Length>300 || codes.Any(x=>!Regex.IsMatch(x,@"^[0-9]{6}$"))) return null;
            return string.Join(",",codes);
        }
    }
}
