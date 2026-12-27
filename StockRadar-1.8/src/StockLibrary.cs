using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StockRadar
{
    public class LinkOptions
    {
        public bool Files=true, Paste=true, Selection=true, Batch=true, Region=true;
        public bool East=true, YM=true, Other=true;
        // An upgrade must not expand the scope of an existing background watcher.
        public bool THS, TDX;
        public bool Auto, ClipboardWatch, Shortcut, Follow;
        public int Action, Key, Method;
        public string Encode(){ return new JavaScriptSerializer().Serialize(this); }
        internal static LinkOptions Decode(string value)
        {
            if(string.IsNullOrEmpty(value))return new LinkOptions();
            var v=new JavaScriptSerializer{RecursionLimit=5,MaxJsonLength=4096}.Deserialize<LinkOptions>(value);
            if(v==null || v.Action<0 || v.Action>3 || v.Key<0 || v.Key>2 || v.Method<0 || v.Method>3)
                throw new InvalidDataException();
            return v;
        }
        static readonly Regex symbolPattern=new Regex(@"\A(?:sh60[0-9]{4}|sh688[0-9]{3}|sz(?:00|30)[0-9]{4}|bj920[0-9]{3})\z");
        internal static bool ValidSymbol(string s){return s!=null && symbolPattern.IsMatch(s);}
    }

    internal partial class Radar
    {
        string libraryId=Guid.NewGuid().ToString("N");
        internal Dictionary<string,string> importRoster;
        async void UpdateImportRoster(ScannerHost host)
        {
            if(host==null)return;
            var data=await host.Request("catalog");
            if(closed || host!=scanner || data.Matches==null || data.Matches.Length<4000)return;
            var entries=new Dictionary<string,string>();
            foreach(var r in data.Matches)
                if(r!=null && LinkOptions.ValidSymbol(r.Code) && !string.IsNullOrWhiteSpace(r.Name))entries[r.Code]=r.Name;
            if(entries.Count>4000)importRoster=entries;
        }
        string ImportName(string symbol)
        {
            string name;
            return importRoster.TryGetValue(symbol,out name)?name:"名单待核对";
        }
        internal bool CommitLibrary(HashSet<string> next)
        {
            if(next.Count>10000 || next.Any(s=>!LinkOptions.ValidSymbol(s)))return false;
            var previous=prefs.Library;
            if(previous.SetEquals(next))return true;
            prefs.Library=next;
            if(!prefs.Save(engine)){prefs.Library=previous;return false;}
            libraryId=Guid.NewGuid().ToString("N");
            if(Real && InMarket)BuildMarketFilters();
            if(Real && page==2 && showMarketEvents)RenderMarketEvents();
            if(Real && scanner!=null)RequestView();
            return true;
        }
        internal void BrowseImports()
        {
            CloseOverlay();
            if(!Real){Say("已保存，在腾讯行情的「市场扫描」查看导入自选");return;}
            Navigate(4);
            rebuilding=true;
            marketSearch.Clear();
            rebuilding=false;
            marketPage=1; boardFilter=0; marketFilter=4;
            marketBody.Children.Clear();marketScroll.ScrollToTop();
            BuildMarketFilters();RequestView();
        }
        bool AddImported(string code)
        {
            var next=new HashSet<string>(prefs.Library);
            return importRoster.ContainsKey(code) && next.Add(code) && CommitLibrary(next);
        }
        // A-share codes are unique in the validated roster. Use text, not numbers,
        // so downstream clients retain leading zeros. No account metadata is shared.
        internal static string[] ExchangeList(IEnumerable<string> codes,int format)
        {
            if(format<0 || format>2)throw new ArgumentOutOfRangeException("format");
            return codes.Where(LinkOptions.ValidSymbol).Distinct().OrderBy(x=>x,StringComparer.Ordinal)
                .Select(s=>format==0?s.ToUpperInvariant():format==1?s.Substring(2):
                    s.Substring(2)+"."+s.Substring(0,2).ToUpperInvariant()).ToArray();
        }
        void ExportLibrary(string[] codes)
        {
            try {
                var d=new SaveFileDialog{
                    Title="导出 "+codes.Length.ToString("N0")+" 只股票 · 在保存类型中选择代码格式",
                    Filter="市场前缀 · SH600519 (*.txt)|*.txt|六位代码 · 000001 (*.txt)|*.txt|市场后缀 · 600519.SH (*.txt)|*.txt",
                    AddExtension=true,DefaultExt=".txt",FileName="StockRadar-导入自选.txt"};
                if(d.ShowDialog(Window)!=true)return;
                string[] items=ExchangeList(codes,d.FilterIndex-1);
                File.WriteAllLines(d.FileName,items,Encoding.ASCII);
                Say("已导出 "+items.Length.ToString("N0")+" 只股票");
            }catch(Exception ex){ Say("无法导出名单 · "+ex.GetBaseException().Message); }
        }
        void OpenLibrary(){new ImportPanel(this).Show(true,null,null,false);}
        internal void OpenImport(){new ImportPanel(this).Show(false,null,null,true);}
        internal void PreviewImport(ImportResult result,string title)
        {
            new ImportPanel(this).Show(false,result,title,false);
        }
    }
}
