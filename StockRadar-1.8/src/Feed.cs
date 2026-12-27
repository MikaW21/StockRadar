using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        readonly LiveEngine market = new LiveEngine();
        Stock lastSimulation, lastReal;
        bool closed, fetching, loadingHistory, adding;
        int epoch, addAttempt;
        DateTime nextRequest;
        string connectionError;
        readonly Dictionary<Stock,DateTime> historyDates = new Dictionary<Stock,DateTime>();
        readonly Dictionary<Stock,DateTime> historyAttempts = new Dictionary<Stock,DateTime>();

        // 可注入离线测试源。正式程序只访问腾讯快照与分时接口。
        internal Func<IEnumerable<string>,List<QuoteSnapshot>> FetchQuotes = Tencent.Fetch;
        internal Func<string,DateTime,List<TimedPrice>> FetchChart = Intraday.Fetch;
        internal Func<DateTime> BeijingNow = () => DateTime.SpecifyKind(DateTime.UtcNow.AddHours(8),DateTimeKind.Unspecified);
        static Visibility Visible(bool condition) { return condition ? Visibility.Visible : Visibility.Collapsed; }

        void SetupModes()
        {
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(Find<Border>("ModeControl"),true);
            Bind("RealMode",()=>SwitchFeed(true));
            Bind("SimMode",()=>SwitchFeed(false));
            Btn("Refresh").Content = Icon("M21,4 V10 H15 M20,9 A8.5,8.5 0 1 0 20,16",Blue,18);
            Btn("AddStock").Content = WithIcon("M4,12 H20 M12,4 V20","添加股票","White");
            Btn("RemoveStock").Content = Icon("M4,6 H20 M10,3 H14 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",Muted,17);
            Bind("Refresh",()=>Poll(true));
            Bind("AddStock",ShowAdd);
            Bind("CancelAdd",HideAdd);
            Bind("ConfirmAdd",SubmitCode);
            Bind("RemoveStock",RemoveStock);
            PaintMode();
        }
        void PaintMode()
        {
            Window.Title = "StockRadar 股市雷达 1.8  ·  " + ModeLabel;
            foreach (var key in new[] {"RealMode","SimMode"})
            {
                var b = Btn(key);
                bool active = Real == (key == "RealMode");
                b.Background = !active ? Brushes.Transparent : Real ? B(Blue) : B("#FFE9BA");
                b.Foreground = !active ? B("#B4C5DD") : Real ? Brushes.White : B("#8C5100");
                b.FontWeight = active ? FontWeights.DemiBold : FontWeights.Normal;
            }
            foreach (var name in new[]{"Test","FirstTest"}) Btn(name).Visibility = Visible(!Real);
            foreach (var name in new[]{"Refresh","AddStock","RemoveStock"}) Btn(name).Visibility = Visible(Real);
            Btn("AddStock").Visibility=Visible(Real && prefs.View.Advanced);
            Btn("HomeK").Visibility = Visible(Real && scannerEnabled);
            Find<TextBox>("Search").ToolTip = Real ? "搜索列表内股票，可用添加股票查询新代码" : "在全部模拟股票中查找";
            Label("Hint").Text = "名称 / 代码   Ctrl F";
            Label("Updated").ToolTip = Real ? "当前选中股票的腾讯报价时间（北京时间），并非本机刷新时间" : "最近一次本机模拟时间";
            Label("Updated").Foreground = B(Muted);
            Label("EmptyText").Text = "暂无预警";
        }

        void InvalidateRequests()
        {
            // 旧请求即使晚到，也不能更改新模式的界面、数据或预警。
            epoch++;
            fetching = loadingHistory = false;
            nextRequest = DateTime.MinValue;
            historyAttempts.Clear();
            market.Reset();
        }
        void StartClock()
        {
            if (paused || closed) return;
            clock.Interval = TimeSpan.FromSeconds(Real ? 1 : 2);
            clock.Start();
            if (Real) Poll();
        }
        internal void SwitchFeed(bool live)
        {
            if (live == Real || closed) return;
            CloseOverlay();
            CloseAi();
            ResetDesk();
            StopScanner();
            if (Find<Grid>("AddDialog").IsVisible) HideAdd();
            clock.Stop();
            InvalidateRequests();
            if (toast != null) toast.Close();
            if(linkWindow!=null)linkWindow.Close();
            if (mini != null) mini.Close();
            if (speech != null) speech.SpeakAsyncCancelAll();
            banner.Stop();
            Find<Border>("Banner").Visibility = Visibility.Collapsed;
            if (Real) lastReal = current; else lastSimulation = current;
            prefs.Live = live;
            selectedGroup="";
            scanDraft=null;
            current = (live ? lastReal : lastSimulation) ?? Stocks.FirstOrDefault(s=>s.Watched) ?? Stocks[0];
            if (!Stocks.Contains(current)) current = Stocks[0];
            connectionError = null;
            paused = false;
            filter = 0; sort = -1; descending = true;
            all = !Stocks.Any(s=>s.Watched) || !current.Watched;
            Find<TextBox>("Search").Clear();
            historyRows.Clear();
            Headers();
            PaintMode();
            RefreshAlerts();
            ResetLinkSession();
            Navigate(!live && page >= 4 ? 0 : page);
            Find<ScrollViewer>("QuotesScroll").ScrollToTop();
            Save();
            StartClock();
            StartScanner();
        }

        string StateFor(Stock stock, DateTime now)
        {
            if (paused) return "已暂停";
            if (connectionError != null) return "连接异常";
            if (stock.Unavailable) return fetching && stock.QuoteTime == DateTime.MinValue ? "连接中" : "暂无报价";
            if (!LiveEngine.InSession(now)) return "非交易时段";
            return LiveEngine.Fresh(stock,now) ? "监控中" : "报价滞后";
        }
        void LiveStatus(bool muted)
        {
            var now = BeijingNow();
            int available = Stocks.Count(s=>!s.Unavailable);
            int fresh = Stocks.Count(s=>LiveEngine.Fresh(s,now));
            string state = paused ? "已暂停" : connectionError != null ? "连接异常" :
                available == 0 ? (fetching ? "连接中" : "暂无报价") :
                !LiveEngine.InSession(now) ? "非交易时段" : fresh == 0 ? "报价滞后" :
                muted ? "无预警" : fresh != Stocks.Count ? "部分更新" : "监控中";
            Label("Running").Text = state;
            Label("Running").ToolTip = connectionError ?? ("已获取 " + available + " / " + Stocks.Count +
                " 只股票。交易时段约每 "+prefs.View.Refresh+" 秒请求一次，其他时间每分钟检查。数据可能延迟。");
            Find<System.Windows.Shapes.Ellipse>("Dot").Fill = B(state == "监控中" ? "#10B184" :
                state == "连接异常" ? Red : state == "非交易时段" ? "#8294B1" : "#D89425");
            bool priced = current.QuoteTime != DateTime.MinValue;
            bool stale = priced && (current.Unavailable || (LiveEngine.InSession(now) && !LiveEngine.Fresh(current,now)));
            Label("Updated").Text = priced ? (stale ? "旧报价  " : "报价  ") +
                current.QuoteTime.ToString("yyyy-MM-dd HH:mm:ss") : fetching ? "正在获取腾讯报价" : "暂无可用报价";
            Label("Updated").Foreground = B(stale ? "#AA6500" : Muted);
            Btn("Refresh").IsEnabled = !fetching && !paused;
            Btn("RemoveStock").IsEnabled = Stocks.Count > 1;
            Label("EmptyText").Text = paused ? "监控已暂停" : connectionError != null ? connectionError + "\n将自动重试，可点击刷新" :
                available == 0 ? "等待腾讯行情" : !LiveEngine.InSession(now) ? "非交易时段，自动预警暂停\n当前显示最近一次报价" :
                fresh == 0 ? "等待新报价，暂不触发预警" : muted ? "请检查策略开关与预警范围" : "暂无预警，正在监控";
        }
        async void Poll(bool manual = false)
        {
            if (!Real || closed || fetching || paused) return;
            DateTime now = BeijingNow();
            if (!manual && now < nextRequest) return;
            int token = epoch;
            fetching = true;
            string[] symbols = Stocks.Select(s=>s.Symbol).ToArray();
            if (page == 0) Status();
            List<QuoteSnapshot> received = null;
            string error = null;
            try { received = await Task.Run(()=>FetchQuotes(symbols)); }
            catch (Exception) { error = "未能连接腾讯行情"; }
            if (closed || token != epoch || !Real) return;
            fetching = false;
            now = BeijingNow();
            var lastStamps = Stocks.ToDictionary(s=>s,s=>s.QuoteTime);
            var hits = market.Apply(Stocks,Rules,received,now,InScope);
            foreach (var item in Stocks)
                if (item.Unavailable || (item.QuoteTime - lastStamps[item]).TotalSeconds > 90)
                    historyDates.Remove(item);
            int ok = Stocks.Count(s=>!s.Unavailable);
            connectionError = error ?? (ok == 0 ? "未收到有效的腾讯报价" : null);
            nextRequest = now.AddSeconds(connectionError != null ? 15 : LiveEngine.InSession(now) ? prefs.View.Refresh : 60);
            if (manual)
            {
                if (connectionError == null) historyAttempts.Clear();
                Say(connectionError ?? ("腾讯行情已刷新  " + ok + " / " + Stocks.Count + " 只"));
            }
            Receive(hits,false);
            Redraw();
            LoadHistory();
        }

        // 只按需补充选中、置顶和可见行的分钟线。历史价格不参与条件判断。
        async void LoadHistory()
        {
            if (closed || !Real || paused || loadingHistory || connectionError != null || !Window.IsLoaded) return;
            int token = epoch;
            loadingHistory = true;
            try
            {
                while (token == epoch && !closed && Real && !paused && connectionError == null)
                {
                    DateTime now = BeijingNow();
                    var preferred = new List<Stock> { current, pinned };
                    if(page==0 && deskCompare) preferred.AddRange(boardStocks.Where(s=>s!=null));
                    if (page == 0)
                    {
                        var viewport = Find<ScrollViewer>("QuotesScroll");
                        var firstRow = Stack("Rows").Children.OfType<Border>().FirstOrDefault();
                        double rowHeight = firstRow != null && firstRow.ActualHeight > 0 ? firstRow.ActualHeight : 54;
                        int start = (int)(viewport.VerticalOffset / rowHeight);
                        int count = Math.Max(1,(int)Math.Ceiling(viewport.ViewportHeight / rowHeight) + 1);
                        preferred.AddRange(Stack("Rows").Children.OfType<Border>().Skip(start).Take(count)
                            .Select(row=>row.Tag as Stock));
                    }
                    Stock item = preferred.FirstOrDefault(s=>s != null && !s.Unavailable && s.QuoteTime != DateTime.MinValue &&
                        (!historyDates.ContainsKey(s) || historyDates[s] != s.QuoteTime.Date) &&
                        (!historyAttempts.ContainsKey(s) || (now - historyAttempts[s]).TotalMinutes >= 2));
                    if (item == null) return;
                    DateTime stamp = item.QuoteTime;
                    List<TimedPrice> rows = null;
                    // A transient failure used to leave the active chart empty until the two-minute retry.
                    for(int attempt=0;attempt<2;attempt++){
                        if(attempt!=0)await Task.Delay(1200);
                        if(token!=epoch || closed || !Real || paused || !Stocks.Contains(item) ||
                            item.QuoteTime.Date!=stamp.Date || connectionError!=null)return;
                        try { rows=await Task.Run(()=>FetchChart(item.Symbol,stamp)); }
                        catch(Exception){ rows=null; }
                        if(rows!=null && rows.Count>0)break;
                    }
                    if (token != epoch || closed) return;
                    if (item.QuoteTime.Date == stamp.Date && Stocks.Contains(item))
                    {
                        historyAttempts[item] = now;
                        if (rows != null && rows.Count > 0)
                        {
                            LiveEngine.MergeHistory(item,rows);
                            historyDates[item] = stamp.Date;
                            quotes[item].Line.Update(item.Points,item.PreviousClose);
                            if (item == current) chart.UpdateLive(item.Samples,item.PreviousClose);
                            if (page==0 && deskCompare) RefreshBoardPrice(item);
                            if (item == pinned) UpdateMini();
                        }
                    }
                    await Task.Delay(330);
                }
            }
            finally { if (token == epoch) loadingHistory = false; }
        }

        void ShowAdd()
        {
            if (!Real) return;
            Find<Grid>("AddDialog").Visibility = Visibility.Visible;
            Find<TextBox>("NewCode").Text = Find<TextBox>("Search").Text.Trim();
            Find<TextBox>("NewCode").Focus(); Find<TextBox>("NewCode").SelectAll();
            AddHint("列表内已有 " + Stocks.Count + " 只，最多可添加至 " + Preferences.Capacity + " 只。",false);
        }
        void AddHint(string message, bool fault = true)
        {
            Label("AddMessage").Text = message;
            Label("AddMessage").Foreground = B(fault ? Red : Muted);
        }
        void HideAdd()
        {
            addAttempt++; adding = false;
            Btn("ConfirmAdd").IsEnabled = Find<TextBox>("NewCode").IsEnabled = true;
            Find<Grid>("AddDialog").Visibility = Visibility.Collapsed;
        }
        async void SubmitCode()
        {
            if (adding || !Real || !Find<Grid>("AddDialog").IsVisible) return;
            string symbol;
            if (!Tencent.TrySymbol(Find<TextBox>("NewCode").Text, out symbol))
            {
                AddHint("请输入有效的沪深北 A 股代码。"); return;
            }
            Stock item = Stocks.FirstOrDefault(s=>s.Symbol == symbol);
            if (item == null)
            {
                if (Stocks.Count >= Preferences.Capacity) { AddHint("列表已满，请先移出一只股票。"); return; }
                int attempt = ++addAttempt;
                adding = true; Btn("ConfirmAdd").IsEnabled = Find<TextBox>("NewCode").IsEnabled = false;
                AddHint("正在向腾讯查询 " + symbol + "…",false);
                List<QuoteSnapshot> result = null;
                try { result = await Task.Run(()=>FetchQuotes(new[]{symbol})); }
                catch (Exception) { }
                if (attempt != addAttempt || closed || !Real) return;
                adding = false; Btn("ConfirmAdd").IsEnabled = Find<TextBox>("NewCode").IsEnabled = true;
                item = Preferences.Placeholder(symbol,true);
                new LiveEngine().Apply(new List<Stock>{item},Rules,result,BeijingNow(),s=>false);
                if (item.Unavailable)
                {
                    AddHint(result == null ? "连接失败，请检查网络后重试。" : "未查到有效报价，请核对代码或稍后再试。");
                    return;
                }
                InvalidateRequests();
                Stocks.Add(item);
                quotes.Add(item,MakeRow(item));
            }
            item.Watched = true;
            HideAdd(); Locate(item); Save();
            Say(item.Name + " 已在腾讯自选股中");
            if (nextRequest == DateTime.MinValue && !paused) Poll();
        }
        void RemoveStock()
        {
            if (!Real || Stocks.Count <= 1) return;
            var stock = current;
            if (MessageBox.Show(Window,"从腾讯行情列表和自选股移出 " + stock.Name + "（" + stock.Code + "）？",
                "移出股票",MessageBoxButton.OKCancel,MessageBoxImage.Question) != MessageBoxResult.OK) return;
            InvalidateRequests();
            if (pinned == stock && mini != null) mini.Close();
            if (toast != null) toast.Close();
            Stocks.Remove(stock); quotes.Remove(stock);
            historyDates.Remove(stock); historyAttempts.Remove(stock);
            current = Stocks.FirstOrDefault(s=>s.Watched) ?? Stocks[0];
            ListMode(!current.Watched);
            Save(); Status();
            if (!paused) Poll();
        }
    }
}
