namespace StockRadar
{
    public partial class MarketConfig
    {
        public string Backup {get;set;}
        public string DailySource {get;set;}
        public string MinuteSource {get;set;}
        public string FlowMode {get;set;}
        public int FastSeconds {get;set;}
    }

    public partial class MarketReport
    {
        public int Elapsed {get;set;}
        public QuoteProbe[] Probes {get;set;}
        public string Preferred {get;set;}
        public string ProbeAt {get;set;}
        public bool ProbeCached {get;set;}
        public FocusStats Focus {get;set;}
    }

    public class FocusStats
    {
        public string At {get;set;}
        public int Requested {get;set;}
        public int Quotes {get;set;}
        public int Flows {get;set;}
    }

    public class QuoteProbe
    {
        public string Source {get;set;}
        public string Latest {get;set;}
        public string Problem {get;set;}
        public int Count {get;set;}
        public int Fresh {get;set;}
        public int Samples {get;set;}
        public int Millis {get;set;}
        public int Age {get;set;}
    }
}
