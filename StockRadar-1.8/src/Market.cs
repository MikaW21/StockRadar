using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;

namespace StockRadar
{
    internal partial class Radar
    {
        internal ScannerHost scanner;
        internal string marketDirectory {get;set;}
        internal MarketReport report;
        internal bool scannerEnabled;
        internal bool editMarket, showMarketEvents;
        bool waiting, scanAction, refreshQueued, scanBroken, rebuilding;
        int revision, marketPage = 1, category, boardFilter, marketFilter;
        string marketOrder = "change", flowLimit = "", scanError;
        bool ascend;
        DateTime lastView;
        readonly DispatcherTimer marketClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly DispatcherTimer findDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        readonly string[] boardNames = {"全部A股","沪市主板","深市主板","创业板","科创板","北交所"};
        readonly string[] rankNames = {"成交热门","涨幅榜","主力流入","顶背离","KD 底背离","低位放量","底背离 + 放量"};
        readonly string[] rankKeys = {"amount","rise","flow","div","kd","vol","kdvol"};
        readonly string[] readiness = {"全部状态","可计算","待补数据","有效报价","导入自选"};
        readonly string[] readinessKeys = {"","ready","missing","live","imported"};
        readonly List<MarketRow> roster = new List<MarketRow>();
        internal TextBox marketSearch;
        internal StackPanel marketBody;
        StackPanel marketHeader, marketActions, marketSummary;
        TextBlock marketTitle, marketFoot, pageLabel, marketHint;
        Button previous, next, scanPause, scanRefresh;
        ScrollViewer marketScroll;
        Grid marketTable;
        Border marketBlank;
        bool InMarket { get { return page >= 4; } }
        bool Ranking { get { return page == 5; } }

        void SetupMarket()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream=asm.GetManifestResourceStream("market_seed.tsv"))
            using (var reader=new StreamReader(stream))
            {
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    var s=line.Split('\t');
                    if (s.Length!=2 || s[0].Length!=8) continue;
                    string sym=s[0];
                    string board=boardNames[sym.StartsWith("bj")?5:sym.StartsWith("sh68")?4:sym.StartsWith("sz30")?3:sym.StartsWith("sh")?1:2];
                    roster.Add(new MarketRow { Code=sym, Name=s[1], Board=board, Status="等待报价" });
                }
            }
            BuildMarketPanel();
            popupClock.Tick+=delegate { ReadMarketPopups(); };
            Bind("MarketStatus",()=>Navigate(4));
            Bind("HomeK",()=>ShowCandles(new MarketRow {
                Code=current.Symbol, Name=current.Name, Price=current.Price, Change=current.Change,
                At=current.QuoteTime==DateTime.MinValue ? "" : current.QuoteTime.ToString("yyyy-MM-dd HH:mm:ss")
            },Math.Max(0,deskPeriod)));
            marketClock.Tick+=delegate {
                if (Real && scanner!=null && !waiting && !scanAction && !paused && !scanBroken &&
                    (InMarket || signalWindow!=null || showMarketEvents || report==null || report.Scanning || (DateTime.UtcNow-lastView).TotalSeconds>14))
                    RequestView();
            };
            findDelay.Tick+=delegate { findDelay.Stop(); RequestView(); };
        }
        void StartScanner()
        {
            if (closed || !Window.IsLoaded) return;
            PaintScanStatus();
            if (!Real || !scannerEnabled || scanner != null) return;
            scanner=new ScannerHost(marketDirectory);
            var core=scanner;
            core.AlertsReady=delegate {
                Window.Dispatcher.BeginInvoke(new Action(delegate {
                    if (!closed && core==scanner && Real && !paused) ReadMarketPopups();
                }));
            };
            marketClock.Start();
            popupClock.Start();
            RequestView();
        }
        void StopScanner()
        {
            DismissMarketMenu();
            recentCharts.Clear();
            CloseSignalWindow();
            revision++;
            popupClock.Stop();
            ResetMarketPopups();
            marketClock.Stop(); findDelay.Stop();
            var old=scanner; scanner=null;
            waiting=scanAction=refreshQueued=scanBroken=false;
            loadingEvents=false; pendingAction=null; pendingPause=false;
            marketEvents=new MarketEvent[0];
            scanDraft=null;
            report=null; scanError=null;
            editMarket=showMarketEvents=false;
            marketBody.Children.Clear();
            if (old!=null) old.Dispose();
        }
        void PaintScanStatus()
        {
            var btn=Btn("MarketStatus");
            var r=report;
            string message=!Real?"离线模拟  ·  30 只":scanBroken?"扫描未连接，点击重试":paused?"监控已暂停":
                r==null?"正在加载沪深北名单": r.Scanning ? "正在扫描  " + r.Done.ToString("N0") + " / " + r.Total.ToString("N0") :
                r.Received==0 ? "全市场  ·  等待报价" : "全市场  " + r.Received.ToString("N0") + " / " + r.Total.ToString("N0") + "   ·   " + r.Session;
            btn.Content=WithIcon("M12,4 A8,8 0 1 0 20,12 M12,8 A4,4 0 1 0 16,12 M12,12 L20,4",message,
                !Real || paused ? "#94A9C2" : scanBroken ? "#FF7D88" : "#72B7FF",false,17);
            btn.Foreground=B(scanBroken ? "#FF8791" : "#BCD0E9");
            btn.ToolTip=scanError ?? "查看市场扫描 · 沪深北股票名单";
            RefreshHealth();
            Label("SideNote").ToolTip=!Real ? "离线模拟" : (r==null ? roster.Count : r.Total).ToString("N0")+" 只 A 股";
        }
        string ScanQuery()
        {
            string keyword=Uri.EscapeDataString(marketSearch.Text.Trim());
            string board=Uri.EscapeDataString(boardNames[boardFilter]);
            string order=ascend?"asc":"desc";
            return "q="+keyword+"&find="+keyword+"&page="+marketPage+"&hp="+marketPage+"&board="+board+"&scope="+board+
                "&watched="+string.Join(",",prefs.LiveStocks.Where(s=>s.Watched).Select(s=>s.Symbol))+
                "&hot="+rankKeys[category]+"&filter="+readinessKeys[marketFilter]+"&sort="+marketOrder+"&order="+order+"&minNet="+(category==2?flowLimit:"");
        }
        void SyncScanPause()
        {
            ResetMarketPopups();
            if (scanner!=null) RequestView(paused?"pause":"resume");
        }
        void RequestView(string action="state")
        {
            if (scanner==null || !Real || closed) return;
            if (waiting && action=="state") { refreshQueued=true; return; }
            if (waiting)
            {
                if (action=="pause") pendingPause=true;
                pendingAction=action;
                refreshQueued=true;
                return;
            }
            QueryEngine(action);
        }
        string pendingAction;
        bool pendingPause;
        async void QueryEngine(string action)
        {
            ScannerHost core=scanner;
            int id=revision;
            string query=ScanQuery();
            waiting=true;
            if (action!="state") scanRefresh.IsEnabled=false;
            try
            {
                var request=query;
                if(action=="state" && (report==null || report.BookID!=libraryId))
                    request+="&bookId="+libraryId+"&book="+string.Join(",",prefs.Library);
                var received=await core.Request(action,request);
                if (id!=revision || closed || core!=scanner) return;
                if (received==null || !string.IsNullOrEmpty(received.Error) || received.Total<=0)
                    throw new InvalidDataException(received==null ? "没有收到扫描结果" : received.Error ?? "名单加载失败");
                bool first=report==null;
                lastView=DateTime.UtcNow;
                scanBroken=false; scanError=null;
                bool changedRoster=first || report.StockDate!=received.StockDate || report.Total!=received.Total;
                report=received;
                if (action!="state" && report.BookID!=libraryId) refreshQueued=true;
                if (changedRoster) UpdateImportRoster(core);
                PaintScanStatus();
                if (InMarket && query==ScanQuery()) RenderMarket();
                if (page==1 && editMarket && first) Navigate(1);
                if (page==2 && showMarketEvents) LoadMarketEvents();
            }
            catch (Exception ex)
            {
                if (id!=revision || closed || core!=scanner) return;
                scanBroken=true; scanError=ex.GetBaseException().Message;
                PaintScanStatus();
                if (InMarket) RenderMarket();
            }
            finally
            {
                if (id==revision && !closed && scanner==core)
                {
                    waiting=false; scanRefresh.IsEnabled=true;
                    if (refreshQueued)
                    {
                        refreshQueued=false;
                        // Even a quick pause/resume must reach the engine and clear queued alerts.
                        var nextAction=pendingPause ? "pause" : pendingAction ?? "state";
                        if (pendingPause && !paused) { pendingAction="resume"; refreshQueued=true; }
                        else pendingAction=null;
                        pendingPause=false;
                        RequestView(nextAction);
                    }
                }
            }
        }
        void RefreshScan()
        {
            if (scanBroken || scanner==null)
            {
                StopScanner(); StartScanner();
                if (paused) SyncScanPause();
            }
            else if (paused) Toggle();
            else { RequestView("refresh"); Say("正在刷新市场报价和资金数据"); }
        }
        void NewQuery(bool debounce=false)
        {
            marketPage=1; marketSelected=null; marketScroll.ScrollToTop();
            findDelay.Stop();
            if (report==null) RenderMarket();
            if (debounce) findDelay.Start(); else RequestView();
        }
        void ChangePage(int amount)
        {
            marketSelected=null;
            marketPage=Math.Max(1,marketPage+amount);
            marketScroll.ScrollToTop();
            if (report==null) RenderMarket();
            RequestView();
        }
        void ShowMarketPage()
        {
            bool changed=marketTitle.Text!=pages[page];
            rebuilding=true;
            marketTitle.Text=pages[page];
            StyleMarketControls();
            if (changed)
            {
                marketSelected=null; marketSearch.Clear(); marketPage=1; boardFilter=0; marketFilter=0;
                marketScroll.ScrollToTop();
            }
            rebuilding=false;
            marketBlank.Visibility=Visible(!Real);
            marketTable.Visibility=Visible(Real);
            if (!Real) return;
            BuildMarketFilters();
            if (changed || report==null)
            {
                marketBody.Children.Clear(); marketHint.Text="正在加载…";
                if (report==null) RenderMarket();
            }
            else RenderMarket();
            RequestView();
        }
        static string Amount(double n)
        {
            return Math.Abs(n)>=100000000 ? (n/100000000).ToString("0.00")+" 亿" : (n/10000).ToString("0.00")+" 万";
        }
        static string DatePart(string at)
        {
            return string.IsNullOrEmpty(at) ? "—" : at.Length>=19 ? at.Substring(5,14) : at;
        }
        static string TimePart(string at)
        {
            return string.IsNullOrEmpty(at) ? "—" : at.Length>=19 ? at.Substring(11,8) : at;
        }
        internal void Track(MarketRow item,bool locate)
        {
            if (!Real || item==null) return;
            string code;
            if (!Tencent.TrySymbol(item.Code,out code)) { Say("暂不支持该代码"); return; }
            var stock=Stocks.FirstOrDefault(s=>s.Symbol==code);
            if (stock==null)
            {
                if (Stocks.Count>=Preferences.Capacity)
                {
                    Say("重点列表已满，请先在行情监控里移出一只股票"); return;
                }
                stock=Preferences.Placeholder(code,true);
                stock.Name=item.Name;
                Stocks.Add(stock); quotes.Add(stock,MakeRow(stock));
                if (!paused) Poll();
            }
            stock.Watched=true;
            Save();
            if (locate) { CloseOverlay(); Locate(stock); }
            else
            {
                Say(item.Name+" 已加入自选股");
                if (InMarket) RenderMarket();
                if (page==2 && showMarketEvents) RenderMarketEvents();
            }
        }
    }
}
