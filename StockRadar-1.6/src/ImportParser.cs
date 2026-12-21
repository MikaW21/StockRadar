using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StockRadar
{
    internal sealed class ImportResult
    {
        public readonly List<string> Symbols = new List<string>();
        public int Duplicates, Rejected;
        public readonly List<string> Examples = new List<string>();
    }

    // One parser for clipboard text, captured rows and exported files.
    // The caller's roster is the only authority on which securities exist.
    internal static class ImportParser
    {
        const int MaxFile = 16 * 1024 * 1024;
        const int MaxRows = 100000, MaxCols = 256;
        static readonly Regex StockCode = new Regex(
            @"^(?:(?<m>SH|SZ|BJ|沪A?|深A?|京A?|北A?|上证|深证|北证)[.:_-]?|(?<d>[012])\.?)?(?<c>[0-9]{6})(?:[.:_-]?(?<s>SH|SS|SZ|BJ|XSHG|XSHE|XBSE))?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex Spaces = new Regex(@"\s+");
        static readonly Regex SplitFields = new Regex(@"[\s,，;；、|()\[\]{}【】《》/]+");
        static readonly Regex Prefix = new Regex(@"(?i)(^|[\s,(;|])((?:SH|SZ|BJ|沪A?|深A?|北A?|京A?))\s+(?=[0-9]{6}(?![0-9]))");
        static readonly Regex InlineLabel = new Regex(@"(^|[\s,(;|])(?:个股|股票|证券)?(?:代码|名称|简称)\s*:\s*");
        static readonly Regex Quotes = new Regex(@"^(?:成交量|成交额|总手|现手|数量|金额|价格|最新价|现价|涨跌幅|总市值|序号|时间|日期|换手率|市盈率|最高价|最低价|成交|市值|VOLUME|AMOUNT|PRICE|DATE|TIME)(?:[（(].*)?$", RegexOptions.IgnoreCase);
        static readonly Regex CodeHeader = new Regex(@"^(?:(?:A股|证券|股票|交易|个股|标的)?代码|证券编号|股票编号|CODE|SYMBOL|TICKER|STOCKCODE|TSCODE|SECURITYCODE)$");
        static readonly Regex NameHeader = new Regex(@"^(?:(?:股票|证券|个股|标的)?(?:名称|简称)|股票名|NAME|STOCKNAME|SECURITYNAME)$");

        public static ImportResult Parse(string text, IDictionary<string,string> roster)
        {
            if (text == null) text = "";
            if (text.Length > MaxFile) throw new InvalidDataException("导入内容过大，请分批导入。");
            var batch = new Batch(roster);
            batch.Text(text);
            return batch.Result;
        }

        public static ImportResult ReadFile(string file, IDictionary<string,string> roster)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > MaxFile) throw new InvalidDataException("文件超过 16 MB，请分批导入。");
                if (ext == ".xlsx")
                {
                    var batch = new Batch(roster);
                    try
                    {
                        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                            Workbook(zip,batch);
                    }
                    catch (XmlException) { throw new InvalidDataException("Excel 文件格式异常，请另存为 CSV 再试。"); }
                    return batch.Result;
                }
                if (!new[]{".csv",".txt",".tsv",".blk",".ebk"}.Contains(ext))
                    throw new InvalidDataException("请选择 TXT、CSV、TSV、文本型 BLK / EBK 或 XLSX 文件。");
                var data = new byte[(int)stream.Length];
                int off=0, len;
                while (off<data.Length && (len=stream.Read(data,off,data.Length-off))>0) off+=len;
                if (off!=data.Length) throw new InvalidDataException("文件读取不完整，请重新导入。");
                return Parse(Decode(data),roster);
            }
        }

        static string Decode(byte[] data)
        {
            var utf8 = new UTF8Encoding(false,true);
            try
            {
                if (data.Length>=3 && data[0]==239 && data[1]==187 && data[2]==191)
                    return utf8.GetString(data,3,data.Length-3);
                if (data.Length>=2 && (data[0]==255 && data[1]==254 || data[0]==254 && data[1]==255))
                    return new UnicodeEncoding(data[0]==254,false,true).GetString(data,2,data.Length-2);
                // Some exported Unicode lists are UTF-16 without a BOM.
                int even=0, odd=0, sample=Math.Min(data.Length,2048);
                for(int i=0;i<sample;i++)
                    if(data[i]==0) { if(i%2==0) even++; else odd++; }
                if(data.Length%2==0 && Math.Max(even,odd)>=3 && Math.Max(even,odd)>Math.Min(even,odd)*4)
                    return new UnicodeEncoding(even>odd,false,true).GetString(data);
                try { return utf8.GetString(data); }
                catch (DecoderFallbackException)
                {
                    return Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,
                        DecoderFallback.ExceptionFallback).GetString(data);
                }
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException("无法识别文件编码，请将股票列表另存为 UTF-8 文本。");
            }
        }

        static string Clean(string raw)
        {
            string s=(raw??"").Trim().Trim('\uFEFF','\u200B','\'','"').Trim();
            if (s.StartsWith("=\"") && s.Length>2) s=s.Substring(2).Trim('"');
            return s;
        }
        static string Key(string raw) { return Spaces.Replace(Clean(raw),"").ToUpperInvariant(); }
        static string Exchange(string value)
        {
            switch(Key(value))
            {
                case "SH": case "SS": case "沪": case "沪A": case "沪市": case "上证": case "上交所":
                case "上海": case "上海A股": case "沪市A股": case "沪市主板": case "科创板":
                case "XSHG": case "1": return "sh";
                case "SZ": case "深": case "深A": case "深市": case "深证": case "深交所":
                case "深圳": case "深圳A股": case "深市A股": case "深市主板": case "创业板":
                case "XSHE": case "0": return "sz";
                case "BJ": case "京": case "京A": case "北": case "北A": case "北证": case "北交所":
                case "北京": case "北京A股": case "北交所A股": case "XBSE": case "2": return "bj";
                default: return "";
            }
        }

        sealed class Batch
        {
            internal readonly ImportResult Result = new ImportResult();
            readonly Dictionary<string,string> numbers = new Dictionary<string,string>();
            readonly Dictionary<string,string> names = new Dictionary<string,string>();
            readonly HashSet<string> seen = new HashSet<string>();
            int code=-1,name=-1,market=-1,rows;
            bool header;
            char delimiter;

            internal Batch(IDictionary<string,string> roster)
            {
                if(roster==null) throw new ArgumentNullException("roster");
                foreach(var entry in roster)
                {
                    string id=entry.Key.ToLowerInvariant();
                    if(id.Length!=8 || !StockCode.IsMatch(id) || Exchange(id.Substring(0,2))=="")continue;
                    Index(numbers,id.Substring(2),id);
                    Index(names,Key((entry.Value??"").Normalize(NormalizationForm.FormKC)),id);
                }
            }
            static void Index(Dictionary<string,string> index,string key,string id)
            {
                if(key.Length==0)return;
                string other;
                index[key]=index.TryGetValue(key,out other) && other!=id ? null : id;
            }

            string ByName(string value)
            {
                string id;
                return names.TryGetValue(Key(value),out id)?id:null;
            }
            // Only a designated code column may restore leading zeros lost in Excel.
            string ByCode(string value,bool pad,out bool looksLikeCode)
            {
                var token=Clean(value);
                if(pad && token.Length>0 && token.Length<6 && token.All(c=>c>='0' && c<='9'))
                    token=token.PadLeft(6,'0');
                var match=StockCode.Match(token);
                looksLikeCode=match.Success;
                string id;
                if(!match.Success || !numbers.TryGetValue(match.Groups["c"].Value,out id) || id==null)return null;
                string prefix=match.Groups["m"].Value, digit=match.Groups["d"].Value, suffix=match.Groups["s"].Value;
                string m=id.Substring(0,2);
                if(prefix!="" && Exchange(prefix)!=m || suffix!="" && Exchange(suffix)!=m)return null;
                // Eastmoney's dotted 0. prefix also covers the Beijing exchange.
                if(digit!="" && Exchange(digit)!=m && !(m=="bj" && token.StartsWith("0.")))return null;
                return id;
            }
            void Take(string id,string source)
            {
                if(id!=null)
                {
                    if(seen.Add(id)) Result.Symbols.Add(id);
                    else Result.Duplicates++;
                    return;
                }
                Result.Rejected++;
                if(Result.Examples.Count<5)
                {
                    var text=Spaces.Replace(source.Trim()," ");
                    Result.Examples.Add(text.Length>32?text.Substring(0,32)+"…":text);
                }
            }

            internal void ResetTable()
            {
                code=name=market=-1;
                header=false; delimiter='\0';
            }
            static string Cell(IList<string> row,int i){return i>=0 && i<row.Count?Clean(row[i]):"";}
            static bool NonStock(string caption)
            {
                return caption=="港股" || caption=="HK" || caption=="美股" || caption=="上证综指" ||
                    caption.EndsWith("指数") || caption.EndsWith("可转债") || caption.EndsWith("基金") ||
                    caption.EndsWith("债券") || caption.EndsWith("ETF",StringComparison.OrdinalIgnoreCase);
            }
            bool TryHeader(IList<string> row)
            {
                int c=-1,n=-1,m=-1,stats=0;
                for(int i=0;i<Math.Min(row.Count,MaxCols);i++)
                {
                    string h=Key(row[i]).Replace("_","");
                    if(CodeHeader.IsMatch(h))c=i;
                    else if(NameHeader.IsMatch(h))n=i;
                    else if(h=="市场" || h=="交易所" || h=="EXCHANGE")m=i;
                    else if(Quotes.IsMatch(h))stats++;
                }
                if(c<0 && n<0 && (stats==0 || stats<row.Count && stats<2))return false;
                if(row.Count>1 && (row.Any(x=>StockCode.IsMatch(Clean(x))) || row.Any(x=>ByName(x)!=null)))return false;
                code=c;name=n;market=m;header=true;
                return true;
            }

            internal void Row(IList<string> row,string source=null)
            {
                if(++rows>MaxRows)throw new InvalidDataException("超过 10 万行，请拆分文件后导入。");
                if(row.Count==0 || row.All(string.IsNullOrWhiteSpace))return;
                if(TryHeader(row))return;
                if(!header){FreeText(source??string.Join("\t",row));return;}
                string token=Cell(row,code), caption=Cell(row,name);
                string fromName=ByName(caption), id=fromName;
                if(code>=0)
                {
                    bool recognized;
                    id=ByCode(token,true,out recognized);
                    if(id!=null && fromName!=null && id!=fromName)id=null;
                    if(fromName==null && NonStock(caption))id=null;
                }
                string rawMarket=Cell(row,market);
                if(id!=null && rawMarket!="" && Exchange(rawMarket)!=id.Substring(0,2))id=null;
                Take(id,token!=""?token:caption!=""?caption:Cell(row,0));
            }

            internal void Text(string source)
            {
                source=source.TrimEnd('\0','\x1a');
                if(source.Any(c=>c<' ' && c!='\r' && c!='\n' && c!='\t'))
                    throw new InvalidDataException("文件包含二进制数据，请在看盘软件中导出文本或 Excel 表格。");
                using(var reader=new StringReader(source))
                {
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        if(line.Length>1024*1024)throw new InvalidDataException("单行内容过长，请分行保存。");
                        if(string.IsNullOrWhiteSpace(line))continue;
                        line=line.Normalize(NormalizationForm.FormKC);
                        if(!header)delimiter=line.Contains("\t")?'\t':line.Contains(",")?',':line.Contains(";")?';':' ';
                        if(!header && line.IndexOf('"')<0 && (line.Length>4096 || line.All(c=>c<128 && !char.IsLetter(c))))
                        {
                            if(++rows>MaxRows)throw new InvalidDataException("超过 10 万行，请分批导入。");
                            FreeText(line);
                        }
                        else Row(delimiter==' '?Spaces.Split(line.Trim()):SplitLine(line,delimiter),line);
                    }
                }
            }

            static IList<string> SplitLine(string line,char sep)
            {
                if(!line.Contains("\""))return line.Split(sep);
                var row=new List<string>();
                bool quoted=false;
                var cell=new StringBuilder();
                for(int i=0;i<line.Length;i++)
                {
                    char c=line[i];
                    if(c=='"' && (quoted || cell.Length==0))
                    {
                        if(quoted && i+1<line.Length && line[i+1]=='"') {cell.Append(c);i++;}
                        else quoted=!quoted;
                    }
                    else if(!quoted && c==sep) {row.Add(cell.ToString());cell.Clear();}
                    else cell.Append(c);
                }
                if(quoted)throw new InvalidDataException("表格中有未闭合的引号或跨行字段，请另存为 XLSX 后导入。");
                row.Add(cell.ToString());
                return row;
            }

            // Some window titles have no separator between a code and its caption.
            // Accept the glued pair only if BOTH halves identify the same stock.
            string JoinedPair(string value)
            {
                if(value.Length<8 || value.Length>40)return null;
                foreach(int width in new[]{6,8})
                {
                    if(value.Length<=width)continue;
                    bool ignored;
                    string first=ByCode(value.Substring(0,width),false,out ignored);
                    if(first!=null && ByName(value.Substring(width))==first)return first;
                    string last=ByCode(value.Substring(value.Length-width),false,out ignored);
                    if(last!=null && ByName(value.Substring(0,value.Length-width))==last)return last;
                }
                return null;
            }

            void FreeText(string line)
            {
                line=Clean(line);
                if(line.Length==0)return;
                if(line.Length<48)
                {
                    string fullName=ByName(line);
                    if(fullName!=null){Take(fullName,line);return;}
                }
                // Accept standalone identifiers, never six digits cut out of a larger number.
                line=Prefix.Replace(InlineLabel.Replace(line,"$1"),"$1$2");
                var fields=SplitFields.Split(line).Select(Clean).Where(x=>x!="").ToArray();
                if(fields.Length==0)return;
                var tokens=new List<KeyValuePair<string,string>>();
                var named=new HashSet<string>();
                var quantities=false;
                bool price=false,foreign=false,hasCode=false;
                foreach(string field in fields)
                {
                    string key=field.TrimEnd(':');
                    if(Quotes.IsMatch(key)){price=true;quantities=true;continue;}
                    if(CodeHeader.IsMatch(key)){price=false;continue;}
                    if(NonStock(key) && ByName(key)==null)foreign=true;
                    if(price)continue;
                    bool numeric;
                    var id=ByCode(field,false,out numeric);
                    if(!numeric && (id=JoinedPair(field))!=null)
                    {
                        named.Add(id);
                        hasCode=true;
                        tokens.Add(new KeyValuePair<string,string>(id,id));
                        continue;
                    }
                    if(numeric)
                    {
                        hasCode=true;
                        tokens.Add(new KeyValuePair<string,string>(field,id));
                        continue;
                    }
                    id=ByName(field);
                    if(id!=null)
                    {
                        named.Add(id);
                        tokens.Add(new KeyValuePair<string,string>(field,id));
                    }
                    else if(field.Contains(".") || field.Contains("%") || (field.Length>7 && field.All(char.IsDigit))) quantities=true;
                    else if(field.Length>0 && field.All(char.IsDigit) && field.Length>=5)
                        tokens.Add(new KeyValuePair<string,string>(field,null));
                }
                if(foreign || tokens.Count==0){Take(null,line);return;}
                if(!hasCode)
                {
                    foreach(var t in tokens)Take(t.Value,t.Key);
                    return;
                }
                // A quote row may contain six-digit volumes and amounts. Prefer the
                // ticker paired with its name, otherwise use the first code on a quote row.
                bool hasPair=tokens.Any(t=>t.Value!=null && named.Contains(t.Value) && StockCode.IsMatch(t.Key));
                bool mixed=!hasPair && !quantities && line.IndexOfAny(new[]{',',';','、'})>=0 &&
                    !line.Contains("\t") && tokens.Count==fields.Length && tokens.All(t=>t.Value!=null);
                if(!hasPair && !mixed && named.Count>0 && (quantities || line.Contains("\t")))
                {
                    Take(null,line);
                    return;
                }
                var pairs=new HashSet<string>();
                foreach(var t in tokens)
                {
                    if(!mixed && t.Value!=null && !StockCode.IsMatch(t.Key))continue;
                    if(hasPair && (!named.Contains(t.Value) || !pairs.Add(t.Value)))continue;
                    Take(t.Value,t.Key);
                    if(quantities && !hasPair)break;
                }
            }
        }

        // Read data only. Never extract archive paths, resolve external URLs,
        // execute formulas, or use a formula's potentially misleading cached value.
        static XmlReader OpenXml(ZipArchiveEntry entry,int chars)
        {
            return XmlReader.Create(entry.Open(),new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null,
                MaxCharactersInDocument=chars, CloseInput=true
            });
        }
        static IEnumerable<XElement> Elements(ZipArchiveEntry entry,string tag)
        {
            using(var xml=OpenXml(entry,32*1024*1024))
                while(xml.Read())
                    if(xml.NodeType==XmlNodeType.Element && xml.LocalName==tag)
                        using(var subtree=xml.ReadSubtree())yield return XElement.Load(subtree);
        }
        static string TextRuns(XElement parent)
        {
            return string.Concat(parent.Descendants().Where(e=>e.Name.LocalName=="t" &&
                e.Parent.Name.LocalName!="rPh").Select(e=>e.Value));
        }
        static int Column(string reference,int fallback)
        {
            if(string.IsNullOrEmpty(reference))return fallback;
            int n=0;
            foreach(char ch in reference)
            {
                if(ch<'A'||ch>'Z')break;
                n=n*26+ch-'A'+1;
                if(n>MaxCols)return MaxCols;
            }
            return n>0?n-1:fallback;
        }
        static string CellText(XElement cell,List<string> shared)
        {
            var ns=cell.Name.Namespace;
            if(cell.Element(ns+"f")!=null)return "";
            var type=(string)cell.Attribute("t");
            if(type=="inlineStr")return TextRuns(cell);
            var v=(string)cell.Element(ns+"v")??"";
            int index;
            if(type=="s")return int.TryParse(v,out index) && index>=0 && index<shared.Count?shared[index]:"";
            return type==null || type=="n" || type=="str"?v:"";
        }
        static IEnumerable<ZipArchiveEntry> Sheets(ZipArchive zip)
        {
            var workbook=zip.GetEntry("xl/workbook.xml");
            var rels=zip.GetEntry("xl/_rels/workbook.xml.rels");
            if(workbook==null || rels==null)
                throw new InvalidDataException("未找到有效的 Excel 工作簿。");
            var paths=new Dictionary<string,string>();
            using(var xml=OpenXml(rels,1024*1024))
                foreach(var r in XDocument.Load(xml).Descendants().Where(e=>e.Name.LocalName=="Relationship"))
                {
                    if((string)r.Attribute("TargetMode")=="External")continue;
                    var target=(string)r.Attribute("Target")??"";
                    target=target.StartsWith("/")?target.Substring(1):"xl/"+target;
                    if(target.StartsWith("xl/worksheets/",StringComparison.Ordinal) && !target.Contains(".."))
                        paths[(string)r.Attribute("Id")??""]=target;
                }
            using(var xml=OpenXml(workbook,1024*1024))
                foreach(var sheet in XDocument.Load(xml).Descendants().Where(e=>e.Name.LocalName=="sheet"))
                {
                    string state=(string)sheet.Attribute("state");
                    if(state!=null && state!="visible")continue;
                    string id=(string)sheet.Attributes().FirstOrDefault(a=>a.Name.LocalName=="id");
                    string path;
                    if(id==null || !paths.TryGetValue(id,out path))continue;
                    var entry=zip.GetEntry(path);
                    if(entry!=null)yield return entry;
                }
        }
        static void Workbook(ZipArchive zip,Batch batch)
        {
            if(zip.Entries.Count>4096 || zip.Entries.Any(e=>e.Length>32*1024*1024) ||
                zip.Entries.Sum(e=>e.Length)>64*1024*1024)
                throw new InvalidDataException("工作簿内容过大，请将股票列表另存为 CSV。");
            var shared=new List<string>();
            var strings=zip.GetEntry("xl/sharedStrings.xml");
            if(strings!=null)
                foreach(var item in Elements(strings,"si"))
                {
                    if(shared.Count>=250000)throw new InvalidDataException("工作簿过大，请将股票列表另存为 CSV。");
                    shared.Add(TextRuns(item));
                }
            var sheets=Sheets(zip).Distinct().ToArray();
            if(sheets.Length==0)throw new InvalidDataException("Excel 文件没有可读取的工作表。");
            foreach(var sheet in sheets)
            {
                batch.ResetTable();
                foreach(var row in Elements(sheet,"row"))
                {
                    string hidden=(string)row.Attribute("hidden");
                    if(hidden=="1" || hidden=="true")continue;
                    var fields=new List<string>();
                    foreach(var cell in row.Elements().Where(e=>e.Name.LocalName=="c"))
                    {
                        int pos=Column((string)cell.Attribute("r"),fields.Count);
                        if(pos>=MaxCols)continue;
                        while(fields.Count<=pos)fields.Add("");
                        string text=CellText(cell,shared);
                        fields[pos]=text.Length>1024?"":text.Normalize(NormalizationForm.FormKC);
                    }
                    batch.Row(fields);
                }
            }
        }
    }
}
