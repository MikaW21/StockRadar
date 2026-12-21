using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace StockRadar
{
    public partial class MarketRule
    {
        public string Notice { get; set; }
    }

    // A missing Notice is the 1.3 behavior. Popup remains the explicit switch on MarketRule.
    public sealed class NoticeOptions
    {
        public bool Sound { get; set; }
        public bool Speech { get; set; }
        public int Fields { get; set; }
        public int Level { get; set; }
        public int Size { get; set; }
        public int Position { get; set; }
        public int Seconds { get; set; }
        public int Click { get; set; }
        public int Frequency { get; set; }
        public int Minutes { get; set; }
        public bool Merge { get; set; }

        public NoticeOptions()
        {
            Fields=9;
            Size=Position=-1;
            Minutes=15;
            Merge=true;
        }
        internal static NoticeOptions Read(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length>2048) return new NoticeOptions();
            try
            {
                // Validate JSON primitive types. Framework property conversion can throw
                // a base Exception or implicitly convert strings to numbers/booleans.
                var data=new JavaScriptSerializer { MaxJsonLength=2048, RecursionLimit=4 }.DeserializeObject(raw) as Dictionary<string,object>;
                if (data==null) return new NoticeOptions();
                var n=new NoticeOptions();
                foreach (var property in typeof(NoticeOptions).GetProperties())
                {
                    object value;
                    if (!data.TryGetValue(property.Name,out value)) continue;
                    if (value==null || property.PropertyType!=value.GetType()) return new NoticeOptions();
                    property.SetValue(n,value,null);
                }
                if (n.Level>=0 && n.Level<=2 && n.Size>=-1 && n.Size<=2 && n.Position>=-1 && n.Position<=3 &&
                    n.Seconds>=-1 && n.Seconds<=300 && n.Click>=0 && n.Click<=3 &&
                    n.Frequency>=0 && n.Frequency<=3 && n.Minutes>0 && n.Minutes<=1440 &&
                    n.Fields>0 && n.Fields<=15) return n;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (FormatException) { }
            catch (OverflowException) { }
            return new NoticeOptions();
        }
        internal string Encode()
        {
            return new JavaScriptSerializer().Serialize(this);
        }
        internal string Words(MarketEvent hit)
        {
            var words=new List<string>();
            if ((Fields&1)!=0) words.Add(hit.Name);
            if ((Fields&2)!=0 && hit.Code.Length==8) words.Add("代码"+string.Join(" ",hit.Code.Substring(2).ToCharArray()));
            if ((Fields&4)!=0 && hit.Price>0) words.Add("价格"+hit.Price.ToString("F2")+"元");
            if ((Fields&8)!=0) words.Add(hit.Rule);
            return string.Join("，",words);
        }
    }

    // The reminder cadence is separate from the scanner's signal cooldown.
    // Only "每天一次" goes to disk, without prices, names or the user's voice preferences.
    internal sealed class NoticeLedger
    {
        readonly Dictionary<string,DateTime> recent=new Dictionary<string,DateTime>();
        readonly Dictionary<string,DateTime> interval=new Dictionary<string,DateTime>();
        readonly HashSet<string> session=new HashSet<string>();
        readonly HashSet<string> daily=new HashSet<string>();
        readonly List<string> additions=new List<string>();
        string day,path;
        bool newDay;

        internal void Begin(DateTime now)
        {
            // The same quote may arrive more than once when data sources change.
            foreach (var key in recent.Where(p=>p.Value<=now).Select(p=>p.Key).ToArray()) recent.Remove(key);
        }

        void LoadDay(DateTime now,string root)
        {
            string stamp=now.ToString("yyyyMMdd",CultureInfo.InvariantCulture);
            if (day==stamp) return;
            day=stamp;
            daily.Clear();
            additions.Clear();
            newDay=true;
            path=string.IsNullOrEmpty(root) ? null : Path.Combine(root,"notices.today");
            if (path==null) return;
            try
            {
                var file=new FileInfo(path);
                if (!file.Exists || file.Length>32*1024*1024 || (file.Attributes&FileAttributes.ReparsePoint)!=0) return;
                using (var reader=new StreamReader(path))
                {
                    if (reader.ReadLine()!=day) return;
                    newDay=false;
                    string line;
                    while ((line=reader.ReadLine())!=null) daily.Add(line);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal bool Admit(MarketEvent hit,NoticeOptions options,DateTime now,string root)
        {
            string key=hit.Code+":"+Convert.ToBase64String(Encoding.UTF8.GetBytes(hit.ID));
            string exact=key+":"+hit.Time;
            if (recent.ContainsKey(exact)) return false;
            switch (options.Frequency)
            {
                case 1:
                    if (!session.Add(key)) return false;
                    break;
                case 2:
                    LoadDay(now,root);
                    if (!daily.Add(key)) return false;
                    additions.Add(key);
                    break;
                case 3:
                    DateTime last;
                    if (interval.TryGetValue(key,out last) && now<last.AddMinutes(options.Minutes)) return false;
                    interval[key]=now;
                    break;
            }
            recent[exact]=now.AddMinutes(2);
            return true;
        }

        internal bool Flush()
        {
            if (path==null || additions.Count==0) return true;
            try
            {
                if (File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return false;
                using (var writer=new StreamWriter(path,!newDay))
                {
                    if (newDay) writer.WriteLine(day);
                    foreach (var item in additions) writer.WriteLine(item);
                }
                newDay=false;
                additions.Clear();
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
