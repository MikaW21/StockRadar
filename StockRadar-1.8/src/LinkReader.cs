using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace StockRadar
{
    internal sealed class LinkWindow
    {
        public IntPtr Handle;
        public string Title, ProcessName, Kind;
        public int ProcessId;
        internal long Started;
    }

    internal sealed class LinkReadResult
    {
        public string Text="", Message="", Channel="";
        public bool Partial, TimedOut, Review;
    }

    // Read-only window discovery and UI Automation. Never send keys, click controls,
    // scroll another application, inspect process memory or copy text to the clipboard.
    internal static class LinkReader
    {
        delegate bool VisitWindow(IntPtr hwnd,IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(VisitWindow visit,IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int key,out int value,int bytes);
        static readonly int ownPid=Process.GetCurrentProcess().Id;
        static readonly SemaphoreSlim workers=new SemaphoreSlim(2,2);
        internal const string PartialMessage="只读取窗口公开的可见行，可能不全。大量股票建议导出文件后导入。";

        // Do not classify a browser, a chat window or an arbitrary document by its title.
        internal static string Classify(string process,string title)
        {
            var name=(process??"").Trim().ToLowerInvariant();
            if(name.EndsWith(".exe",StringComparison.Ordinal))name=name.Substring(0,name.Length-4);
            switch(name)
            {
                case "eastmoney": case "emdesk": case "东方财富": case "东方财富终端":
                    return "east";
                case "mainfree": case "mainchoice": case "emmain":
                    if((title??"").Contains("东方财富")) return "east";
                    break;
                case "emoney": case "益盟操盘手": case "益盟":
                    return "ym";
                case "ymcps": case "emoneyclient": case "emoney3": case "emoney4":
                    if((title??"").Contains("益盟")) return "ym";
                    break;
                case "hexin": case "hexin64": case "同花顺":
                    return "ths";
                case "ths": case "thsclient":
                    if((title??"").Contains("同花顺"))return "ths";
                    break;
                case "tdxw": case "tdxw64": case "通达信":
                    return "tdx";
                case "tdx": case "tdx64":
                    if((title??"").Contains("通达信"))return "tdx";
                    break;
            }
            return "other";
        }

        internal static string SourceName(LinkWindow source)
        {
            if(source==null)return "选择窗口";
            switch(source.Kind)
            {
                case "east":return "东方财富";
                case "ym":return "益盟";
                case "ths":return "同花顺";
                case "tdx":return "通达信";
                default:
                    string name=source.ProcessName??"其他软件";
                    return name.Length>9?name.Substring(0,8)+"…":name;
            }
        }

        // Never treat an authentication or order window as a source, including
        // explicitly chosen "other" windows and sub-panes in a market terminal.
        static readonly string[] privateLabels={"登录","登陆","密码","口令","验证码","账号","帐号","账户","帐户",
            "资金余额","持仓","委托","下单","买入股票","卖出股票","成交回报","交割单","银行卡","银证转账","身份证","手机号"};
        internal static bool PrivateText(string value)
        {
            if(string.IsNullOrEmpty(value))return false;
            foreach(var label in privateLabels)
                if(value.IndexOf(label,StringComparison.Ordinal)>=0)return true;
            return false;
        }

        static LinkWindow Inspect(IntPtr hwnd)
        {
            int pid,cloaked;
            if(hwnd==IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                GetWindowThreadProcessId(hwnd,out pid)==0 || pid==ownPid || pid<=0) return null;
            if(DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked!=0) return null;
            var buf=new StringBuilder(512);
            if(GetWindowText(hwnd,buf,buf.Capacity)==0) return null;
            string title=buf.ToString().Trim();
            if(title.Length==0 || PrivateText(title)) return null;
            try
            {
                using(var p=Process.GetProcessById(pid))
                {
                    string name=p.ProcessName;
                    if(string.Equals(name,"StockRadar",StringComparison.OrdinalIgnoreCase))return null;
                    return new LinkWindow{Handle=hwnd,Title=title,ProcessName=name,ProcessId=pid,
                        Kind=Classify(name,title),Started=p.StartTime.ToUniversalTime().Ticks};
                }
            }
            catch(ArgumentException) { return null; }
            catch(InvalidOperationException) { return null; }
            catch(System.ComponentModel.Win32Exception) { return null; }
        }

        public static List<LinkWindow> Windows()
        {
            var result=new List<LinkWindow>();
            EnumWindows((h,unused)=>{
                var w=Inspect(h);
                if(w!=null)result.Add(w);
                return result.Count<128;
            },IntPtr.Zero);
            return result;
        }

        internal static bool Same(LinkWindow a, LinkWindow b)
        {
            return a!=null && b!=null && a.Handle!=IntPtr.Zero && a.Handle==b.Handle && a.ProcessId==b.ProcessId &&
                a.Started==b.Started && a.ProcessName==b.ProcessName && a.Kind==b.Kind;
        }

        public static bool IsValid(LinkWindow source)
        {
            return source!=null && Same(source,Inspect(source.Handle));
        }

        internal static bool Permitted(LinkWindow source, LinkOptions options)
        {
            if(source==null || options==null || PrivateText(source.Title))return false;
            switch(source.Kind){
                case "east":return options.East;
                case "ym":return options.YM;
                case "ths":return options.THS;
                case "tdx":return options.TDX;
                case "other":return options.Other;
                default:return false;
            }
        }

        internal static bool Allowed(LinkWindow source,LinkOptions options,LinkWindow bound)
        {
            return Permitted(source,options) && (bound==null ? source.Kind!="other" : Same(source,bound));
        }

        // Only a manual click in StockRadar may inspect the previous window. A
        // background timer always uses the actual foreground window, never Z order.
        public static LinkWindow Foreground(LinkOptions options,bool manual=false)
        {
            if(!options.East && !options.YM && !options.THS && !options.TDX)return null;
            var hwnd=GetForegroundWindow();
            int pid;
            if(GetWindowThreadProcessId(hwnd,out pid)==0)return null;
            LinkWindow active=null;
            if(pid==ownPid)
            {
                if(!manual)return null;
                EnumWindows((h,unused)=>{
                    int other,cloaked;
                    if(!IsWindowVisible(h) || IsIconic(h) || GetWindowThreadProcessId(h,out other)==0 ||
                        other==ownPid || DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0)return true;
                    // A rejected nonempty caption is a boundary, not permission to
                    // keep looking through other applications underneath it.
                    if(GetWindowText(h,new StringBuilder(2),2)==0)return true;
                    active=Inspect(h);
                    return false;
                },IntPtr.Zero);
            }
            else active=Inspect(hwnd);
            return Allowed(active,options,null)?active:null;
        }

        static LinkReadResult Empty(string message)
        {
            return new LinkReadResult{Message=message};
        }

        // Some third-party accessibility providers block a native call. Keep such a
        // call off the UI thread and do not create unlimited waiting worker threads.
        internal static async Task<LinkReadResult> Bounded(Func<LinkReadResult> read,int timeout)
        {
            if(!workers.Wait(0))return new LinkReadResult{TimedOut=true,Partial=true,
                Message="窗口仍在响应，请稍后重试或改用文件导入。"};
            var job=Task.Run(()=>{
                try{return read();}
                catch(Exception){return Empty("该窗口不支持读取，请试用区域识别或文件导入。");}
                finally{workers.Release();}
            });
            using(var timer=new CancellationTokenSource())
            {
                if(await Task.WhenAny(job,Task.Delay(timeout,timer.Token)).ConfigureAwait(false)!=job)
                    return new LinkReadResult{TimedOut=true,Partial=true,Message="读取窗口超时，请试用区域识别或文件导入。"};
                timer.Cancel();
                return await job.ConfigureAwait(false);
            }
        }

        const string unavailable="窗口已关闭、最小化或切到受限页面，请返回行情页重新选择。";
        static LinkReadResult FromCaption(string title)
        {
            var code=SingleCode(title);
            return code==null?Empty("标题中没有唯一的 A 股代码，请尝试选中行或框选代码。"):
                new LinkReadResult{Text=code,Channel="窗口标题",Message="已从窗口标题读取股票代码。"};
        }

        internal static LinkReadResult Caption(LinkWindow source)
        {
            var current=source==null?null:Inspect(source.Handle);
            return Same(source,current)?FromCaption(current.Title):Empty(unavailable);
        }

        public static async Task<LinkReadResult> ReadAsync(LinkWindow source,bool batch=false,int timeoutMs=1600)
        {
            int timeout=Math.Max(250,Math.Min(8000,timeoutMs));
            var current=source==null?null:Inspect(source.Handle);
            if(!Same(source,current))return Empty(unavailable);
            var result=await Bounded(()=>ReadContent(current.Handle,current.Title,batch,timeout-80),timeout)
                .ConfigureAwait(false);
            var after=Inspect(current.Handle);
            if(!Same(current,after))return Empty(unavailable);
            if(!batch)
            {
                if(SingleCode(current.Title)!=SingleCode(after.Title))
                    return Empty("读取时股票发生切换，请等报价稳定后重试。");
                // Some custom-drawn quote windows never answer UI Automation calls.
                // A timeout must not make the caption path unavailable or auto-save it.
                if(result.TimedOut && result.Text.Length==0 && SingleCode(after.Title)!=null)
                {
                    result=FromCaption(after.Title);
                    result.Review=result.TimedOut=true;
                    result.Message="选中行响应超时，已改读标题。请核对，或将识别方式设为「仅窗口标题」。";
                }
            }
            return result;
        }

        // A window caption like "东方财富" is also a stock name. Never import a
        // caption by company name alone. Avoid interpreting decimals and dates.
        const string market=@"SH|SZ|BJ|SS|XSHG|XSHE|XBSE|沪市?|深市?|沪A|深A|京A?|北A?|上证|深证|北证";
        // The OS can suspend a busy provider thread for more than 100 ms. The
        // outer operation still has its own deadline and its input is capped.
        static readonly TimeSpan patternLimit=TimeSpan.FromSeconds(1);
        static readonly Regex codes=new Regex(
            @"(?<![A-Za-z0-9.])(?:("+market+@")[ \t.:_-]*)?([0-9]{6})(?:[.:_-]?(SH|SZ|BJ|SS|XSHG|XSHE|XBSE))?(?![A-Za-z0-9]|\.[0-9])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,patternLimit);
        static readonly string[] excludedLabels={"指数","上证综指","上证综合","沪指","沪综指","深成指","深证成指",
            "创业板指","创业板综","中证","沪深300","科创50","上证50","深证100","期权","期货","转债","港股","美股"};
        static readonly Regex excluded=new Regex(@"(?:^|[^A-Za-z])(?:ETF|LOF|HK|US)(?![A-Za-z])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,patternLimit);
        static readonly Regex numericField=new Regex(
            @"(?:成交量|成交额|数量|金额|总手|现手|买量|卖量|时间|日期|序号|总市值|流通市值)\s*[:：]?\s*$",
            RegexOptions.CultureInvariant,patternLimit);
        static readonly Regex labelledCode=new Regex(
            @"^\s*(?:当前|选中)?(?:股票|证券|个股|标的)代码\s*[:：]?\s*",
            RegexOptions.CultureInvariant,patternLimit);
        static string Exchange(string tag)
        {
            switch(tag.ToUpperInvariant()){
                case "SH":case "SS":case "XSHG":case "沪":case "沪市":case "沪A":case "上证":return "sh";
                case "SZ":case "XSHE":case "深":case "深市":case "深A":case "深证":return "sz";
                case "BJ":case "XBSE":case "北":case "京":case "北A":case "京A":case "北证":return "bj";
                default:return "";
            }
        }
        static string Narrow(string value)
        {
            // Fullwidth digits and punctuation occur in Chinese captions. Avoid
            // compatibility-normalizing arbitrary Unicode numbers into stock codes.
            char[] copy=null;
            for(int i=0;i<value.Length;i++){
                char c=value[i];
                if(c<'！' || c>'～')continue;
                if(copy==null)copy=value.ToCharArray();
                copy[i]=(char)(c-0xfee0);
            }
            return copy==null?value:new string(copy);
        }
        internal static string SingleCode(string text)
        {
            if(string.IsNullOrEmpty(text) || text.Length>65536 || PrivateText(text))return null;
            text=Narrow(text);
            foreach(var label in excludedLabels)
                if(text.IndexOf(label,StringComparison.Ordinal)>=0)return null;
            try{return ParseCode(text);}
            catch(RegexMatchTimeoutException){return null;}
        }
        static string ParseCode(string text)
        {
            if(excluded.IsMatch(text))return null;
            string result=null;
            foreach(Match match in codes.Matches(text))
            {
                var prefix=Exchange(match.Groups[1].Value);
                var suffix=Exchange(match.Groups[3].Value);
                string symbol;
                if(prefix=="" && suffix=="" && match.Index>0){
                    int size=Math.Min(24,match.Index);
                    if(numericField.IsMatch(text.Substring(match.Index-size,size)))continue;
                }
                if(prefix!="" && suffix!="" && prefix!=suffix)return null;
                if(!Tencent.TrySymbol((prefix!=""?prefix:suffix)+match.Groups[2].Value,out symbol)){
                    if(prefix!="" || suffix!="")return null;
                    continue;
                }
                if(result!=null && result!=symbol)return null;
                result=symbol;
            }
            return result;
        }

        internal static LinkReadResult ReadContent(IntPtr hwnd,string title,bool batch,int budget)
        {
            if(PrivateText(title))return Empty("请先切换到行情窗口。");
            var reader=new Snapshot(batch,budget);
            try {reader.Walk(AutomationElement.FromHandle(hwnd));}
            catch(ElementNotAvailableException){return Empty("窗口已更新，请重新读取。");}
            catch(InvalidOperationException){reader.Limited=true;}
            catch(COMException){reader.Limited=true;}
            return reader.Result(title);
        }

        // UIA is a view of controls, not an export of the entire watchlist. Avoid
        // reading editable controls, password fields and unrelated panes. Prefer the
        // focused list to sidebars. Hidden and virtualized rows stay untouched.
        sealed class Snapshot
        {
            sealed class Group
            {
                public readonly List<string> Lines=new List<string>();
                public bool Focus;
            }
            sealed class Row
            {
                public readonly List<string> Cells=new List<string>();
                public bool Focus,Selected,Restricted;
            }
            readonly List<Group> groups=new List<Group>();
            readonly Group loose=new Group();
            readonly HashSet<string> focused=new HashSet<string>(), selected=new HashSet<string>(),
                labelled=new HashSet<string>();
            readonly TreeWalker walker=TreeWalker.ControlViewWalker;
            readonly CacheRequest cache=new CacheRequest();
            readonly Stopwatch watch=Stopwatch.StartNew();
            readonly bool batch;
            readonly int budget;
            int nodes,chars,rootPid;
            internal bool Limited;
            public Snapshot(bool all,int milliseconds)
            {
                batch=all;
                budget=milliseconds;
                cache.TreeScope=TreeScope.Element;
                cache.Add(AutomationElement.ControlTypeProperty);
                cache.Add(AutomationElement.ProcessIdProperty);
                cache.Add(AutomationElement.NameProperty);
                cache.Add(AutomationElement.IsOffscreenProperty);
                cache.Add(AutomationElement.IsPasswordProperty);
                cache.Add(AutomationElement.HasKeyboardFocusProperty);
                cache.Add(SelectionItemPattern.IsSelectedProperty);
            }
            bool Stop()
            {
                if(watch.ElapsedMilliseconds>=budget || nodes>=14000 || chars>=1024*1024)Limited=true;
                return Limited;
            }

            public void Walk(AutomationElement root)
            {
                if(root!=null){
                    rootPid=root.Current.ProcessId;
                    WalkChildren(root,null,null,0);
                }
            }

            void WalkChildren(AutomationElement parent,Group group,Row row,int depth)
            {
                if(depth>=24 || Stop())return;
                for(var item=walker.GetFirstChild(parent,cache);item!=null;item=walker.GetNextSibling(item,cache))
                {
                    if(Stop())break;
                    nodes++;
                    Visit(item,group,row,depth);
                    if(Stop())break;
                }
            }

            // A large grid can expose thousands of virtual children. For a
            // single-stock request, ask its selection provider first.
            bool ReadSelection(AutomationElement list,Group group,int depth)
            {
                try
                {
                    if(depth>=24)return false;
                    object pattern;
                    if(!list.TryGetCurrentPattern(SelectionPattern.Pattern,out pattern))return false;
                    var items=((SelectionPattern)pattern).Current.GetSelection();
                    if(items==null || items.Length==0)return false;
                    if(items.Length>32){many=true;return true;}
                    int previous=selected.Count+focused.Count;
                    foreach(var item in items)
                    {
                        if(Stop())break;
                        var current=item.GetUpdatedCache(cache);
                        var data=current.Cached;
                        if(data.ProcessId!=rootPid || data.IsOffscreen || data.IsPassword || data.ControlType==ControlType.Edit)continue;
                        var row=new Row{Selected=true};
                        Visit(current,group,row,depth+1);
                        Remember(row,string.Join("\t",row.Cells));
                    }
                    return selected.Count+focused.Count>previous;
                }
                catch(InvalidOperationException){return false;}
                catch(COMException){return false;}
            }

            bool many;
            void Remember(Row row,string text)
            {
                if(row.Restricted)return;
                string symbol=SingleCode(text);
                if(symbol!=null)(row.Focus?focused:selected).Add(symbol);
                else if(text.Length<65536 && codes.Matches(Narrow(text)).Count>1)many=true;
            }

            void Visit(AutomationElement item,Group group,Row row,int depth)
            {
                var c=item.Cached;
                var type=c.ControlType;
                if(c.ProcessId!=rootPid || c.IsOffscreen || c.IsPassword || type==ControlType.Edit || type==ControlType.TitleBar ||
                    type==ControlType.Button || type==ControlType.MenuBar || type==ControlType.Menu ||
                    type==ControlType.ComboBox || type==ControlType.ToolBar || type==ControlType.ScrollBar ||
                    type==ControlType.Header || type==ControlType.Window)return;
                string name=(c.Name??"").Trim();
                if(name.Length>2048)name=name.Substring(0,2048);
                if(PrivateText(name)){
                    if(row!=null)row.Restricted=true;
                    return;
                }
                if(type==ControlType.DataGrid || type==ControlType.List || type==ControlType.Table || type==ControlType.Tree)
                {
                    group=new Group();
                    groups.Add(group);
                    row=null;
                    if(!batch && ReadSelection(item,group,depth))return;
                }
                bool picked=object.Equals(item.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty,true),true);
                bool start=row==null && (type==ControlType.DataItem || type==ControlType.ListItem ||
                    type==ControlType.TreeItem || type==ControlType.Custom && (picked || c.HasKeyboardFocus));
                if(start)
                {
                    row=new Row();
                    if(group==null)group=loose;
                }
                if(group!=null && c.HasKeyboardFocus)group.Focus=true;
                if(row!=null)
                {
                    row.Selected|=picked;
                    row.Focus|=c.HasKeyboardFocus;
                    if(name!="" && !row.Cells.Contains(name) && row.Cells.Count<64)
                    {
                        row.Cells.Add(name);
                        chars+=name.Length;
                    }
                }
                else if((type==ControlType.Text || type==ControlType.Custom || type==ControlType.Pane) && name.Length>0)
                {
                    if(batch && type==ControlType.Text && name.Any(char.IsDigit))
                    {
                        foreach(string line in name.Split('\n'))
                        {
                            string symbol=SingleCode(line);
                            if(symbol==null)continue;
                            var bucket=group??loose;
                            bucket.Lines.Add(symbol);
                            chars+=symbol.Length;
                        }
                    }
                    else if(!batch && (c.HasKeyboardFocus || labelledCode.IsMatch(name)))
                    {
                        var symbol=SingleCode(name);
                        if(symbol!=null)(c.HasKeyboardFocus?focused:labelled).Add(symbol);
                    }
                }
                if(type!=ControlType.Text && type!=ControlType.Image)
                    WalkChildren(item,group,row,depth+1);
                if(!start || row.Restricted)return;
                string lineText=string.Join("\t",row.Cells);
                if(batch)
                {
                    // Return just the ticker, never the original cells (e.g. holdings,
                    // transaction details or account labels) to the import workflow.
                    var code=SingleCode(lineText);
                    if(code!=null)group.Lines.Add(code);
                }
                else if(row.Selected || row.Focus)Remember(row,lineText);
            }

            public LinkReadResult Result(string title)
            {
                if(batch)
                {
                    var best=groups.Where(g=>g.Lines.Count>0).OrderByDescending(g=>g.Focus)
                        .ThenByDescending(g=>g.Lines.Count).FirstOrDefault()??loose;
                    return new LinkReadResult{
                        Text=string.Join("\n",best.Lines.Take(6500)),Partial=true,TimedOut=watch.ElapsedMilliseconds>=budget,
                        Message=best.Lines.Count==0?"未读取到列表，请试用区域识别或文件导入。":
                            (Limited?"已达到读取上限。":"")+PartialMessage};
                }
                if(many || focused.Count>1 || selected.Count>1 ||
                    focused.Count==1 && selected.Count==1 && !focused.SetEquals(selected))
                    return Empty("检测到多个选中项，请只选择一只股票。");
                var caption=SingleCode(title);
                if(!Limited || focused.Count==1)
                {
                    var hits=focused.Count>0?focused:selected;
                    if(hits.Count==1){
                        string code=hits.First();
                        bool conflict=caption!=null && caption!=code || labelled.Count>0 && !labelled.Contains(code);
                        return new LinkReadResult{Text=code,Channel="选中行",Review=conflict||Limited,
                            Message=conflict?"选中行与其他信息不同，请核对选中行。":Limited?"窗口响应不完整，请核对。":"已读取当前股票。"};
                    }
                    if(labelled.Count==1 && caption==null)
                        return new LinkReadResult{Text=labelled.First(),Channel="代码标签",Review=true,
                            Message="已从公开的股票代码标签识别，请核对。"};
                }
                if(caption!=null){
                    var result=FromCaption(title);
                    result.Review=Limited || labelled.Count>0 && !labelled.Contains(caption);
                    if(result.Review)result.Message="选中行未能核实，请核对标题代码。";
                    return result;
                }
                return new LinkReadResult{Partial=Limited,TimedOut=watch.ElapsedMilliseconds>=budget,
                    Message="未找到明确选中的股票，请选中一行，或改用区域识别。"};
            }
        }
    }
}
