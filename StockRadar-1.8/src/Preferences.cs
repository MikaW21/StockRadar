using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace StockRadar
{
    internal class Preferences
    {
        public bool Live = true;
        public DesktopOptions View = new DesktopOptions();
        internal LinkOptions Links = new LinkOptions();
        internal HashSet<string> Library = new HashSet<string>();
        internal bool Custom { get { return customPath!=null; } }
        internal string LocalFile {get{return FilePath;}}
        public List<Rule> LiveRules = Engine.DefaultRules();
        public List<Stock> LiveStocks = new List<Stock>();
        public const int Capacity = 50;
        public bool Popup = true, Sound = false, Speech = false;
        public int Scope = 1, Action = 0, Seconds = 10;
        private readonly string customPath;

        public Preferences(string path = null)
        {
            customPath = path;
            string[] defaults = { "sh600036", "sz000001", "sh600519", "sz300750", "sh601318", "sz002594", "sh600900", "sz000858",
                "sh600000", "sz000333", "sh601398", "sz000651", "sh601857", "sh600030", "sh601888", "sz002415" };
            foreach (var symbol in defaults) LiveStocks.Add(Placeholder(symbol,LiveStocks.Count < 8));
        }

        public static Stock Placeholder(string symbol, bool watched)
        {
            return new Stock { Symbol = symbol, Code = symbol.Substring(2), Name = symbol.Substring(0,2) == "sh" ? "沪市股票" :
                symbol.StartsWith("sz") ? "深市股票" : "北交所股票", Sector = symbol.StartsWith("sh") ? "沪市" : symbol.StartsWith("sz") ? "深市" : "北交所",
                Watched = watched, Unavailable = true, VolumeRatio = double.NaN, Delta = double.NaN };
        }

        private string FilePath
        {
            get
            {
                if (customPath != null) return Path.GetFullPath(customPath);
                string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(folder)) throw new IOException();
                return Path.Combine(folder, "StockRadar", "preferences-1.8.xml");
            }
        }

        internal static string SettingsToRead(string current)
        {
            if (File.Exists(current)) return current;
            string folder = Path.GetDirectoryName(current);
            foreach (string name in new[] { "preferences-1.7.xml", "preferences-1.6.xml", "preferences-1.5.xml", "preferences-1.4.xml", "preferences-1.3.xml", "preferences-1.2.xml", "preferences-1.1.xml", "preferences.xml" })
            {
                string candidate = Path.Combine(folder, name);
                if (File.Exists(candidate)) return candidate;
            }
            return current;
        }

        private static bool Valid(int scope, int action, int seconds)
        {
            return scope >= 0 && scope <= 3 && action >= 0 && action <= 3 &&
                (seconds == 5 || seconds == 10 || seconds == 15 || seconds == 30);
        }

        private static bool ValidThreshold(int index, double value)
        {
            return value >= 0.1 && value <= (index == 3 ? 20 : 10);
        }

        public bool Load(Engine e)
        {
            return LoadFrom(e,null);
        }

        internal bool LoadFrom(Engine e,string import)
        {
            try
            {
                var options = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 512*1024
                };
                XElement root;
                string source = import ?? (customPath == null ? SettingsToRead(FilePath) : FilePath);
                using (var input = File.OpenRead(source))
                using (var reader = XmlReader.Create(input, options))
                    root = XElement.Load(reader);
                int version = (int)root.Attribute("version");
                if (root.Name != "preferences" || (version != 1 && version != 2)) return false;
                var view=DesktopOptions.Decode((string)root.Element("desktop"));
                var links=LinkOptions.Decode((string)root.Element("linkOptions"));
                var library=new HashSet<string>();
                foreach(var symbol in ((string)root.Element("library")??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))
                    if(!LinkOptions.ValidSymbol(symbol) || !library.Add(symbol) || library.Count>10000)return false;
                bool popup = (bool)root.Attribute("popup");
                bool sound = (bool)root.Attribute("sound");
                bool speech = (bool)root.Attribute("speech");
                int scope = (int)root.Attribute("scope");
                int action = (int)root.Attribute("action");
                int seconds = (int)root.Attribute("seconds");
                if (!Valid(scope, action, seconds)) return false;

                // 先完整解析并校验，避免损坏的文件只应用了一部分设置。
                var stocks = root.Elements("stock").ToDictionary(x => (string)x.Attribute("code"),
                    x => (bool)x.Attribute("watched"));
                if (e.Stocks.Any(stock => !stocks.ContainsKey(stock.Code))) return false;
                var rules = root.Elements("rule").ToDictionary(x => (string)x.Attribute("name"),
                    x => new { Enabled = (bool)x.Attribute("enabled"), Threshold = (double)x.Attribute("threshold") });
                for (int i = 0; i < e.Rules.Count; i++)
                    if (!ValidThreshold(i, rules[e.Rules[i].Name].Threshold)) return false;

                if (version == 2)
                {
                    var real = root.Element("tencent");
                    var symbols = new HashSet<string>();
                    var pool = new List<Stock>();
                    foreach (var item in real.Elements("stock"))
                    {
                        string symbol;
                        if (!Tencent.TrySymbol((string)item.Attribute("symbol"),out symbol) || !symbols.Add(symbol)) return false;
                        pool.Add(Placeholder(symbol,(bool)item.Attribute("watched")));
                    }
                    if (pool.Count == 0 || pool.Count > Capacity) return false;
                    var realRules = Engine.DefaultRules();
                    var map = real.Elements("rule").ToDictionary(x => (string)x.Attribute("name"));
                    for (int i = 0; i < realRules.Count; i++)
                    {
                        var item = map[realRules[i].Name];
                        realRules[i].Enabled = (bool)item.Attribute("enabled");
                        realRules[i].Threshold = (double)item.Attribute("threshold");
                        if (!ValidThreshold(i,realRules[i].Threshold)) return false;
                    }
                    Live = (bool)real.Attribute("active");
                    LiveStocks = pool; LiveRules = realRules;
                }
                View=view;
                Links=links;
                Library=library;
                Popup = popup;
                Sound = sound;
                Speech = speech;
                Scope = scope;
                Action = action;
                Seconds = seconds;
                foreach (Stock stock in e.Stocks) stock.Watched = stocks[stock.Code];
                foreach (Rule rule in e.Rules)
                {
                    rule.Enabled = rules[rule.Name].Enabled;
                    rule.Threshold = rules[rule.Name].Threshold;
                }
                return true;
            }
            catch (FileNotFoundException) { return import==null; }
            catch (DirectoryNotFoundException) { return import==null; }
            catch (Exception) { return false; }
        }

        public bool Save(Engine e)
        {
            string temp = null;
            try
            {
                if (!Valid(Scope, Action, Seconds) || Library.Count>10000 || !Library.All(LinkOptions.ValidSymbol)) return false;
                for (int i = 0; i < e.Rules.Count; i++)
                    if (!ValidThreshold(i, e.Rules[i].Threshold)) return false;
                if (LiveStocks.Count < 1 || LiveStocks.Count > Capacity) return false;
                for (int i = 0; i < LiveRules.Count; i++) if (!ValidThreshold(i,LiveRules[i].Threshold)) return false;
                var root = new XElement("preferences",
                    new XAttribute("version", 2), new XAttribute("popup", Popup),
                    new XAttribute("sound", Sound), new XAttribute("speech", Speech),
                    new XAttribute("scope", Scope), new XAttribute("action", Action),
                    new XAttribute("seconds", Seconds),
                    new XElement("desktop",View.Encode()),
                    new XElement("library",string.Join(",",Library.OrderBy(symbol=>symbol))),
                    new XElement("linkOptions",Links.Encode()),
                    new XElement("tencent", new XAttribute("active", Live),
                        LiveStocks.Select(s => new XElement("stock", new XAttribute("symbol", s.Symbol), new XAttribute("watched", s.Watched))),
                        LiveRules.Select(r => new XElement("rule", new XAttribute("name", r.Name), new XAttribute("enabled", r.Enabled),
                            new XAttribute("threshold", r.Threshold)))),
                    e.Stocks.Select(s => new XElement("stock", new XAttribute("code", s.Code),
                        new XAttribute("watched", s.Watched))),
                    e.Rules.Select(r => new XElement("rule", new XAttribute("name", r.Name),
                        new XAttribute("enabled", r.Enabled), new XAttribute("threshold", r.Threshold))));
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var output = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    temp = candidate;
                    root.Save(output);
                    output.Flush(true);
                }
                // 在同一目录完成写入后原子替换。失败时保留旧文件。
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                temp = null;
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                if (temp != null)
                {
                    try { File.Delete(temp); }
                    catch (Exception) { }
                }
            }
        }
    }
}
