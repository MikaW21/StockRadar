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
        public string Text="", Message="";
        public bool Partial, TimedOut;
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
            switch((process??"").ToLowerInvariant())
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
            }
            return "other";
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
            if(title.Length==0) return null;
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

        static bool Same(LinkWindow a, LinkWindow b)
        {
            return a!=null && b!=null && a.Handle!=IntPtr.Zero && a.Handle==b.Handle && a.ProcessId==b.ProcessId &&
                a.Started==b.Started && a.ProcessName==b.ProcessName && a.Kind==b.Kind;
        }

        public static bool IsValid(LinkWindow source)
        {
            return source!=null && Same(source,Inspect(source.Handle));
        }

        internal static bool Allowed(LinkWindow source,bool east,bool ym,LinkWindow bound)
        {
            return source!=null && (source.Kind=="east" ? east : source.Kind=="ym" ? ym :
                source.Kind=="other" && Same(source,bound));
        }

        // Clicking the StockRadar button brings it to the front. In that case only
        // look one external window back in Z order. Never hunt for a random quote app.
        public static LinkWindow Foreground(bool east,bool ym,LinkWindow bound=null)
        {
            if(!east && !ym && bound==null)return null;
            var hwnd=GetForegroundWindow();
            int pid;
            if(GetWindowThreadProcessId(hwnd,out pid)==0)return null;
            LinkWindow active=null;
            if(pid==ownPid)
            {
                EnumWindows((h,unused)=>{
                    active=Inspect(h);
                    return active==null;
                },IntPtr.Zero);
            }
            else active=Inspect(hwnd);
            return Allowed(active,east,ym,bound)?active:null;
        }

        static LinkReadResult Empty(string message)
        {
            return new LinkReadResult{Message=message};
        }

        // Some third-party accessibility providers block a native call. Keep such a
        // call off the UI thread and do not create unlimited waiting worker threads.
        internal static async Task<LinkReadResult> Bounded(Func<LinkReadResult> read,int timeout)
        {
            if(!workers.Wait(0))return Empty("窗口仍在响应，请稍后重试或改用文件导入。");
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

        public static Task<LinkReadResult> ReadAsync(LinkWindow source,bool batch=false,int timeoutMs=1600)
        {
            int timeout=Math.Max(250,Math.Min(8000,timeoutMs));
            return Bounded(()=>{
                var current=source==null?null:Inspect(source.Handle);
                const string unavailable="来源窗口已关闭、最小化或发生变化，请重新选择。";
                if(!Same(source,current)) return Empty(unavailable);
                var result=ReadContent(current.Handle,current.Title,batch,timeout-80);
                return IsValid(current)?result:Empty(unavailable);
            },timeout);
        }

        // A window caption like "东方财富" is also a stock name. Never import a
        // caption by company name alone. Avoid interpreting decimals and dates.
        static readonly Regex codes=new Regex(
            @"(?<![A-Za-z0-9.])(?:(SH|SZ|BJ)[\s.:：-]*)?([0-9]{6})(?:\.(SH|SZ|BJ))?(?![A-Za-z0-9]|\.[0-9])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        internal static string SingleCode(string text)
        {
            if(string.IsNullOrEmpty(text) || text.Contains("指数") || text.Contains("账户") ||
                text.Contains("账号") || text.Contains("密码"))return null;
            string result=null;
            foreach(Match match in codes.Matches(text))
            {
                var prefix=match.Groups[1].Value;
                var suffix=match.Groups[3].Value;
                string symbol;
                if(prefix!="" && suffix!="" && !string.Equals(prefix,suffix,StringComparison.OrdinalIgnoreCase))return null;
                if(!Tencent.TrySymbol((prefix!=""?prefix:suffix)+match.Groups[2].Value,out symbol)) continue;
                if(result!=null && result!=symbol)return null;
                result=symbol;
            }
            return result;
        }

        internal static LinkReadResult ReadContent(IntPtr hwnd,string title,bool batch,int budget)
        {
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
                public int WithCode;
                public bool Focus;
            }
            sealed class Row
            {
                public readonly List<string> Cells=new List<string>();
                public bool Focus,Selected;
            }
            readonly List<Group> groups=new List<Group>();
            readonly Group loose=new Group();
            readonly HashSet<string> focused=new HashSet<string>(), selected=new HashSet<string>();
            readonly TreeWalker walker=TreeWalker.ControlViewWalker;
            readonly CacheRequest cache=new CacheRequest();
            readonly Stopwatch watch=Stopwatch.StartNew();
            readonly bool batch;
            readonly int budget;
            int nodes,chars;
            internal bool Limited;
            public Snapshot(bool all,int milliseconds)
            {
                batch=all;
                budget=milliseconds;
                cache.TreeScope=TreeScope.Element;
                cache.Add(AutomationElement.ControlTypeProperty);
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
                if(root!=null)WalkChildren(root,null,null,0);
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
                        if(data.IsOffscreen || data.IsPassword || data.ControlType==ControlType.Edit)continue;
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
                string symbol=SingleCode(text);
                if(symbol!=null)(row.Focus?focused:selected).Add(symbol);
            }

            void Visit(AutomationElement item,Group group,Row row,int depth)
            {
                var c=item.Cached;
                var type=c.ControlType;
                if(c.IsOffscreen || c.IsPassword || type==ControlType.Edit || type==ControlType.TitleBar ||
                    type==ControlType.Button || type==ControlType.MenuBar || type==ControlType.Menu ||
                    type==ControlType.ComboBox || type==ControlType.ToolBar || type==ControlType.ScrollBar ||
                    type==ControlType.Header || type==ControlType.Window)return;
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
                string name=(c.Name??"").Trim();
                if(name.Length>2048)name=name.Substring(0,2048);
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
                else if(type==ControlType.Text && name.Length>0)
                {
                    if(batch && name.Any(char.IsDigit))
                    {
                        foreach(string line in name.Split('\n'))
                        {
                            string symbol=SingleCode(line);
                            if(symbol==null)continue;
                            var bucket=group??loose;
                            bucket.Lines.Add(symbol);
                            bucket.WithCode++;
                            chars+=symbol.Length;
                        }
                    }
                    else if(!batch && c.HasKeyboardFocus)
                    {
                        var symbol=SingleCode(name);
                        if(symbol!=null)focused.Add(symbol);
                    }
                }
                if(type!=ControlType.Text && type!=ControlType.Image)
                    WalkChildren(item,group,row,depth+1);
                if(!start)return;
                string lineText=string.Join("\t",row.Cells);
                if(batch)
                {
                    if(lineText.Length>0)
                    {
                        group.Lines.Add(lineText);
                        if(SingleCode(lineText)!=null)group.WithCode++;
                    }
                }
                else if(row.Selected || row.Focus)Remember(row,lineText);
            }

            public LinkReadResult Result(string title)
            {
                if(batch)
                {
                    var best=groups.Where(g=>g.Lines.Count>0).OrderByDescending(g=>g.WithCode>0)
                        .ThenByDescending(g=>g.Focus).ThenByDescending(g=>g.WithCode)
                        .ThenByDescending(g=>g.Lines.Count).FirstOrDefault();
                    if(best==null || best.WithCode==0 && loose.WithCode>0)best=loose;
                    return new LinkReadResult{
                        Text=string.Join("\n",best.Lines.Take(6500)),Partial=true,TimedOut=watch.ElapsedMilliseconds>=budget,
                        Message=best.Lines.Count==0?"未读取到列表，请试用区域识别或文件导入。":
                            (Limited?"已达到读取上限。":"")+PartialMessage};
                }
                if(!Limited || focused.Count==1)
                {
                    var hits=focused.Count>0?focused:selected;
                    if(many || hits.Count>1)return Empty("检测到多个选中项，请只选择一只股票。");
                    if(hits.Count==1)return new LinkReadResult{Text=hits.First(),Message="已读取当前股票。"};
                }
                string code=SingleCode(title);
                if(code!=null)return new LinkReadResult{Text=code,Message="已从窗口标题读取股票代码。"};
                return new LinkReadResult{Partial=Limited,TimedOut=watch.ElapsedMilliseconds>=budget,
                    Message="未找到明确选中的股票，请选中一行，或改用区域识别。"};
            }
        }
    }
}
