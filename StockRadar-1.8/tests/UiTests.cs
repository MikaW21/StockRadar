using System;
using System.Collections.Generic;
using System.Threading;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StockRadar
{
    internal static partial class UiTests
    {
        private static string screenshots;

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            window.UpdateLayout();
        }

        // 仅渲染应用自己的控件。测试不截取桌面，也不向操作系统发送输入。
        private static void Capture(Window window, string name)
        {
            Layout(window);
            Check(window.IsVisible && window.ActualWidth > 0 && window.ActualHeight > 0, "Window not visible: " + name);
            if (screenshots == null) return;
            FrameworkElement content = (FrameworkElement)window.Content;
            int width = (int)Math.Ceiling(window.ActualWidth);
            int height = (int)Math.Ceiling(window.ActualHeight);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string path = Path.Combine(screenshots, name + ".png");
            using (FileStream output = File.Create(path)) encoder.Save(output);
            Console.WriteLine("Saved {0} ({1} x {2})", path, width, height);
        }

        private static void Click(Radar ui, string name)
        {
            Button button = ui.Find<Button>(name);
            Check(button != null && button.IsEnabled && button.IsVisible, "Inactive button: " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }

        private static void Select(Radar ui, Stock stock, string query)
        {
            TextBox search = ui.Find<TextBox>("Search");
            search.Text = query;
            UIElementCollection rows = ui.Find<StackPanel>("Rows").Children;
            Check(rows.Count == 1 && rows[0] is Border, "Expected one result for " + query);
            rows[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Check(ui.Find<TextBlock>("StockName").Text == stock.Name &&
                ui.Find<TextBlock>("StockCode").Text.Contains(stock.Code), "Selection failed: " + query);
            Click(ui, "ClearSearch");
            Check(search.Text == "", "Search was not cleared");
        }

        private static Window ToolWindow(Window main)
        {
            Layout(main);
            var other = Application.Current.Windows.Cast<Window>().Where(w => w != main && w.IsVisible).ToArray();
            Check(other.Length == 1, "Expected one popup or floating window, got " + other.Length);
            return other[0];
        }

        private static void Run(string path)
        {
            var prefs = new Preferences(path) { Live = false };
            var ui = new Radar(prefs,false);
            Window main = ui.Window;
            main.ShowActivated = false;
            main.ShowInTaskbar = false;
            main.Show();
            Capture(main, "home");
            var stocks = ui.engine.Stocks;
            var rows = ui.Find<StackPanel>("Rows").Children;
            int watched = stocks.Count(s => s.Watched);
            Check(rows.Count == watched && watched > 2, "Watch list mismatch");
            Check(ui.Find<Grid>("Plot").Children.OfType<PriceChart>().Any(p => p.ActualHeight > 0), "Missing price plot");

            Click(ui, "Pause");
            CheckDeskLayout(ui,path);
            int count = stocks[0].Points.Count;
            ui.Advance();
            Check(stocks[0].Points.Count == count && ui.Find<TextBlock>("Running").Text == "已暂停", "Pause failed");
            Click(ui, "Universe");
            Check(rows.Count == stocks.Count, "All stocks unavailable");
            Click(ui, "Watched");
            Check(rows.Count == watched, "Watch list unavailable");
            Select(ui, stocks.Last(), stocks.Last().Name);
            Select(ui, stocks[0], stocks[0].Code);
            Click(ui, "Pause");
            ui.Advance();
            Check(stocks[0].Points.Count > count && ui.Find<TextBlock>("Running").Text == "监控中", "Resume failed");

            // 逐个测试放量、下跌与拉升，最后回到首只自选股。
            for (int i = 2; i >= 0; i--)
            {
                Select(ui, stocks[i], stocks[i].Code);
                ui.Demo(stocks[i], i);
                Window popup = ToolWindow(main);
                if (i == 0) Capture(popup, "popup");
                if (i == 1)
                {
                    ui.Locate(stocks.Last());
                    var panel = (StackPanel)((Border)popup.Content).Child;
                    var button = (Button)((StackPanel)panel.Children[2]).Children[0];
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                    Check(!popup.IsVisible && ui.Find<TextBlock>("StockName").Text == stocks[1].Name, "Alert jump failed");
                }
                else popup.Close();
                Check(ui.Find<TextBlock>("AlertCount").Text == (3 - i).ToString(), "Missing demo alert");
            }
            Capture(main, "alerts");
            ui.ShowMini(stocks[0]);
            Window mini = ToolWindow(main);
            Capture(mini, "mini");
            mini.Close();

            string[] titles = { "预警策略", "预警记录", "设置" };
            string[] names = { "rules", "history", "settings" };
            for (int i = 0; i < titles.Length; i++)
            {
                ui.Navigate(i + 1);
                Check(ui.Find<TextBlock>("PageTitle").Text == titles[i] &&
                    ui.Find<StackPanel>("Body").Children.Count > 0, "Empty page: " + names[i]);
                Capture(main, names[i]);
            }
            ui.Navigate(0);
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            Capture(main, "compact");
            Check(ui.Find<Grid>("Plot").ActualHeight > 0, "Plot collapsed in compact mode");

            Select(ui, stocks[0], stocks[0].Code);
            Click(ui, "FavDetail");
            Check(!stocks[0].Watched && rows.Count == watched - 1, "Removing a favorite failed");
            var restored = new Engine();
            Check(new Preferences(path).Load(restored) && !restored.Stocks[0].Watched, "Preference round trip failed");
            Click(ui, "FavDetail");
            Check(stocks[0].Watched && rows.Count == watched, "Adding a favorite failed");
            // Make all stocks qualify and check filtering separately from the engine.
            prefs.Popup = false;
            foreach (var rule in ui.engine.Rules) rule.Enabled = false;
            ui.Advance();
            ui.engine.Rules[2].Threshold = 0.1;
            ui.engine.Rules[2].Enabled = true;
            prefs.Scope = 0;
            ui.Advance();
            Check(ui.Find<TextBlock>("AlertCount").Text == "4", "Current-stock filter failed");
            Check(Application.Current.Windows.Count == 1, "Muted popup still appeared");
            prefs.Scope = 2;
            ui.engine.Rules[2].Enabled = false;
            ui.Advance();
            ui.engine.Rules[2].Enabled = true;
            ui.Advance();
            Check(ui.Find<TextBlock>("AlertCount").Text == "32", "Market filter or cooldown failed");
            ui.Navigate(2);
            Check(ui.Find<StackPanel>("Body").Children.Count == 32, "Missing history");
            ui.Navigate(0);
            prefs.Popup = true;
            ui.ShowMini(stocks[0]);
            ui.Demo(stocks[1],2);
            ui.Demo(stocks[2],2);
            Check(Application.Current.Windows.Count == 3, "Multiple popup windows accumulated");
            main.Close();
            Check(Application.Current.Windows.Count == 0, "Closing the app left windows open");
        }

        private static void Until(Window w, Func<bool> done, string reason, int ms = 12000)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                Layout(w);
                if (done()) return;
                Thread.Sleep(35);
            } while(started.ElapsedMilliseconds < ms);
            throw new Exception("Timed out: " + reason);
        }

        private static void FeedTests(bool online)
        {
            Console.WriteLine("Starting {0} feed checks.",online ? "online" : "offline");
            string path = Path.Combine(Path.GetTempPath(),"StockRadar-feed-" + Guid.NewGuid().ToString("N") + ".xml");
            var settings = new Preferences(path) { Popup=false };
            var ui = new Radar(settings,false);
            Window w = ui.Window;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            int calls = 0;
            var now = new DateTime(2026,12,18,10,0,0);
            var gate = new ManualResetEventSlim(false);
            bool fail = false, delay = false;
            try
            {
                if (!online)
                {
                    ui.BeijingNow = () => now;
                    ui.FetchQuotes = codes => {
                        Interlocked.Increment(ref calls);
                        if (fail) throw new IOException("offline");
                        if (delay) gate.Wait(5000);
                        return codes.Select(code=>new QuoteSnapshot { Symbol=code, Name="回放测试", Time=now,
                            Price=12.50, PreviousClose=12, High=12.9, Low=11.6, Change=4.17, VolumeRatio=3.5 }).ToList();
                    };
                    int minuteAttempts=0;
                    ui.FetchChart = (code,time) => Interlocked.Increment(ref minuteAttempts)==1 ? new List<TimedPrice>() : new List<TimedPrice> {
                        new TimedPrice { Time=time.AddMinutes(-2), Price=12.45 }, new TimedPrice { Time=time.AddMinutes(-1), Price=12.32 } };
                }
                w.Show();
                Console.WriteLine("Window shown.");
                var first = settings.LiveStocks.First();
                var running = ui.Find<TextBlock>("Running");
                var count = ui.Find<TextBlock>("AlertCount");
                Until(w,()=>first.Price > 0 && first.Samples.Count > 1,"network quotes or minute data",24000);
                Console.WriteLine("First series rendered.");
                Check(count.Text == "0", "Baseline triggered an alert");
                Check(!ui.Find<Button>("Test").IsVisible && w.Title.Contains("腾讯"),"Live controls mismatch");
                Check(ui.Find<TextBlock>("StockName").Text == first.Name && ui.Find<TextBlock>("Updated").Text.Contains(first.QuoteTime.ToString("MM-dd")), "Timestamp or name mismatch");
                if (online)
                {
                    Console.WriteLine("Live UI: {0}/{1}, {2} {3:yyyy-MM-dd HH:mm:ss}, status {4}",
                        settings.LiveStocks.Count(s=>!s.Unavailable),settings.LiveStocks.Count,first.Name,first.QuoteTime,running.Text);
                    Until(w,()=>settings.LiveStocks.Take(8).All(s=>s.Samples.Count>1),"watchlist minute charts",35000);
                    Capture(w,"tencent");
                    Click(ui,"Import"); PressMarket(w,"OpenSingleStock");
                    ui.Find<TextBox>("NewCode").Text="688981";
                    Capture(w,"tencent-add");
                    Click(ui,"ConfirmAdd");
                    Until(w,()=>settings.LiveStocks.Count==17 && settings.LiveStocks.Last().Samples.Count>1 &&
                        ui.Find<Button>("Refresh").IsEnabled,"online symbol addition",23000);
                    Check(ui.Find<TextBlock>("StockCode").Text.Contains("688981"),"Online add not focused");
                    ui.Locate(first);
                    ui.ShowMini(first);
                    var tool = ToolWindow(w);
                    Capture(tool,"tencent-mini");
                    tool.Close();
                    w.Width=w.MinWidth; w.Height=w.MinHeight;
                    Capture(w,"tencent-compact");
                    Click(ui,"SimMode"); Layout(w);
                    Check(w.Title.Contains("模拟") && ui.Find<Button>("Test").IsVisible,"Switch to simulation failed");
                    Console.WriteLine("Live UI tests passed");
                    return;
                }
                Check(running.Text=="监控中","Expected monitored quote");
                Click(ui,"Import"); PressMarket(w,"OpenSingleStock"); Layout(w);
                ui.Find<TextBox>("NewCode").Text="999999";
                Click(ui,"ConfirmAdd");
                Check(ui.Find<Grid>("AddDialog").IsVisible && settings.LiveStocks.Count==16,"Rejected code should not mutate list");
                ui.Find<TextBox>("NewCode").Text="600001";
                Click(ui,"ConfirmAdd");
                Until(w,()=>settings.LiveStocks.Count==17 && ui.Find<Button>("Refresh").IsEnabled,"add and refresh");
                Check(settings.LiveStocks.Last().Watched && ui.Find<TextBlock>("StockCode").Text.Contains("600001"),"Added symbol not focused");
                Console.WriteLine("Add stock passed.");
                fail=true;
                Click(ui,"Refresh");
                Until(w,()=>first.Unavailable && running.Text=="连接异常","offline status");
                Check(ui.Find<TextBlock>("Updated").Text.Contains("旧报价") && first.Price>0,"Lost the last usable quote");
                fail=false;
                now=now.AddSeconds(10);
                Click(ui,"Refresh");
                Until(w,()=>!first.Unavailable,"recovery");
                Check(count.Text=="0","Reconnect triggered an alert");
                ui.ShowMini(first);
                settings.LiveRules[0].Threshold=3.1;
                delay=true;
                int before=calls;
                Click(ui,"Refresh");
                Until(w,()=>calls>before,"in-flight refresh");
                Click(ui,"SimMode");
                Layout(w);
                Check(Application.Current.Windows.Count==1 && !settings.Live && ui.engine.Rules[0].Threshold==1.5,"Leaked settings or mini");
                ui.Demo(ui.engine.Stocks[0],0);
                gate.Set(); Thread.Sleep(100); Layout(w);
                Check(ui.Find<TextBlock>("StockName").Text==ui.engine.Stocks[0].Name && count.Text=="1","Late network overwrote simulation");
                var restored = new Preferences(path);
                Check(restored.Load(new Engine()) && !restored.Live && restored.LiveStocks.Count==17 && restored.LiveRules[0].Threshold==3.1,"Feed or rules not persisted");
                delay=false;
                Click(ui,"RealMode");
                Until(w,()=>ui.Find<Button>("Refresh").IsEnabled,"switch back to Tencent");
                Check(count.Text=="0" && !ui.Find<Button>("Test").IsVisible,"Simulated history on live page");
                Click(ui,"SimMode"); Layout(w);
                Check(count.Text=="1","Simulated history lost");
                Console.WriteLine("Mode, add, persistence, failure, recovery and stale return tests passed.");
            }
            finally
            {
                gate.Set();
                if (w.IsVisible) w.Close();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // A provider can be temporarily unavailable. Retry only after the chart has
        // actually finished with an error. A stuck request must still fail the test.
        private static void WaitForChart(Radar ui,int period,string label)
        {
            var main=ui.Window;
            var overlay=ui.Find<Grid>("Overlay");
            Layout(main);
            var action=Visuals<Button>(overlay).Single(b=>b.Name=="CandleAi");
            for(int attempt=0;attempt<2;attempt++)
            {
                Until(main,()=>action.IsEnabled,label+" request",35000);
                if(ui.candles!=null && ui.candles.Length>0 && ui.candlePlot.IsVisible) return;
                var error=Visuals<TextBlock>(overlay).Select(t=>t.Text)
                    .FirstOrDefault(t=>t!=null && (t.Contains("失败") || t.Contains("超时") || t.Contains("暂无 K 线")));
                if(error==null || attempt==1)
                    throw new Exception(label+" failed: "+(error??"Chart unavailable without a feed error"));
                Console.WriteLine("{0} retry after provider error: {1}",label,error);
                ui.LoadCandles(period);
            }
        }

        private static void MarketTests(bool online)
        {
            var id="StockRadar-18-"+Guid.NewGuid().ToString("N");
            string root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),id));
            Directory.CreateDirectory(root);
            var settings=new Preferences(Path.Combine(root,"settings.xml")){Popup=false};
            var ui=new Radar(settings);
            ui.marketDirectory=Path.Combine(root,"Market");
            var main=ui.Window;
            main.ShowInTaskbar=false; main.ShowActivated=false;
            if (!online)
            {
                ui.FetchQuotes=codes=>new List<QuoteSnapshot>();
                ui.FetchChart=(symbol,time)=>new List<TimedPrice>();
            }
            try
            {
                main.Show(); Layout(main);
                ui.Navigate(4);
                Until(main,()=>ui.report!=null && ui.marketBody.Children.Count==30,"Desktop scanner launch",30000);
                Check(ui.report.Total>=5000,"Missing stocks");
                ui.marketSearch.Text="平安银行";
                Until(main,()=>ui.report.Count==1 && ui.marketBody.Children.Count==1,"Search through market");
                var match=ui.report.Rows[0];
                Check(match.Code=="sz000001","Wrong exchange");
                ui.marketSearch.Clear();
                Until(main,()=>ui.marketBody.Children.Count==30,"Restore market list");
                ui.Navigate(1); ui.editMarket=true; ui.Navigate(1);
                Check(ui.Find<StackPanel>("Body").Children.Count>=7,"Missing scanner rules");
                Capture(main,"scan-settings");
                ui.Navigate(2); ui.showMarketEvents=true; ui.Navigate(2);
                Capture(main,"scan-history");
                ui.Navigate(4);
                if (online)
                {
                    Until(main,()=>ui.report.Received>4000 && !ui.report.Scanning && ui.report.Pulse!=null && ui.report.Pulse.Total>100,"Live all market",110000);
                    Check(ui.report.FlowReady>=ui.report.Pulse.Flows && ui.report.FlowReady<=ui.report.Total,"Unexpected market-wide fund count");
                    Console.WriteLine("LIVE: {0} total, {1} quotes, {2} flows, {3} ready, timestamp {4}",ui.report.Total,ui.report.Received,ui.report.Pulse.Flows,ui.report.Ready,ui.report.Latest);
                    Capture(main,"all-market");
                    // Use the completed quote for the header, not the startup roster.
                    ui.marketSearch.Text="平安银行";
                    Until(main,()=>ui.report.Count==1 && ui.report.Rows.Length==1 && ui.report.Rows[0].Code=="sz000001" &&
                         ui.report.Rows[0].Price>0,"Quote in chart header",25000);
                    match=ui.report.Rows[0];
                    ui.marketSearch.Clear();
                    Until(main,()=>ui.marketBody.Children.Count==30,"Restore quoted rows");
                    ui.Navigate(5);
                    Until(main,()=>ui.marketBody.Children.Count>0,"Hot list",25000);
                    Capture(main,"rankings");
                    ui.ShowCandles(match);
                    WaitForChart(ui,0,"Daily candlesticks");
                    Console.WriteLine("Day bars: "+ui.candles.Length);
                    Capture(main,"candles");
                    PressMarket(main,"CandleAi");
                    Until(main,()=>ui.AiData!=null && ui.AiData.Symbol=="sz000001" && ui.AiData.HasPrice &&
                        ui.AiData.Chart.Contains("日 K"),"Candle → current stock's data");
                    Capture(ui.AiWindow,"ai-market");
                    PressMarket(ui.AiWindow,"Evidence");
                    Capture(ui.AiWindow,"ai-evidence");
                    PressMarket(ui.AiWindow,"Return");
                    ui.LoadCandles(2);
                    WaitForChart(ui,2,"Minute candlesticks");
                    Check(ui.AiData.Chart.Contains("日 K"),"Changed the reviewed data without permission");
                    PressMarket(ui.AiWindow,"Reload");
                    Until(main,()=>ui.AiData.Chart.Contains("5 分") && ui.AiData.Chart.Contains("成交量"),"Refresh 5 minute chart snapshot");
                    ui.AiWindow.Close();
                    Capture(main,"intraday-bars");
                    ui.CloseOverlay();
                    ui.Navigate(0);
                    Until(main,()=>settings.LiveStocks.Take(8).All(s=>s.Samples.Count>1),"complete overview sparklines",42000);
                    Capture(main,"desktop");
                    CaptureDesk(ui);
                }
                else
                {
                    Capture(main,"seed");
                    CheckMarketKeys(ui);
                    CheckChartRecovery(ui,match);
                    CheckInlineChart(ui,settings);
                    var example=new MarketRow{ Code="sh688981",Name="中芯国际" };
                    ui.Track(example,false);
                    Check(settings.LiveStocks.Any(s=>s.Symbol==example.Code && s.Watched),"Watch from scanner failed");
                    var report=ui.scanner.Request("configure","",ui.report.Config).Result;
                    Check(report.Error==null && report.Config!=null,"Saving scanner rules failed");
                }
                var host=ui.scanner;
                Check(host.ProcessId>0,"Scanner did not start");
                ui.Navigate(0);
                Check(ui.Find<Button>("HomeK").IsVisible,"Missing K line shortcut");
                Click(ui,"HomeK");Layout(main);
                Check(ui.candlePlot!=null,"K line shortcut did not open the chart");
                ui.CloseOverlay();
                CheckWorkspace(ui,settings,online);
                CheckImportFlow(ui,settings,online);
                if(!online) { ui.Navigate(1,true); CheckNoticeEditor(ui); }
                var lateBatch = online ? null : CheckMarketPopups(ui,settings);
                Click(ui,"SimMode");Layout(main);
                if (lateBatch != null)
                {
                    ui.ReceiveMarketPopups(lateBatch);
                    Check(ui.marketToast==null,"Late market notification reached simulation");
                }
                Check(!ui.Find<Button>("HomeK").IsVisible,"Real K line shortcut visible in simulation");
                Check(host.ProcessId==0 && ui.scanner==null && !settings.Live,"Scanner left running in simulation");
                ui.Navigate(5);
                Capture(main,"offline-mode");
                Check(ui.scanner==null,"Offline started market");
                Console.WriteLine("StockRadar scanner UI passed.");
            }
            finally
            {
                if (main.IsVisible) main.Close();
                if(Directory.Exists(root) && Path.GetFileName(root)==id &&
                    string.Equals(Path.GetDirectoryName(root),Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(root,true);
            }
        }
        [STAThread]
        public static int Main(string[] args)
        {
            string path = Path.Combine(Path.GetTempPath(), "StockRadar-" + Guid.NewGuid().ToString("N") + ".xml");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // Directly raised button events run outside Application.Run. Marshal await continuations like WPF does.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            app.DispatcherUnhandledException += (o,e) => {
                Console.Error.WriteLine(e.Exception.GetType().Name + " " + e.Exception.Message);
                Console.Error.WriteLine(e.Exception.StackTrace);
            };
            try
            {
                var folder = args.FirstOrDefault(arg=>arg != "--online");
                if (folder != null) screenshots = Directory.CreateDirectory(folder).FullName;
                EngineTests.Main();
                AiClientTests.Run();
                CheckAiDesk();
                CheckVisualLayout();
                ImportParserTests.Run();
                LinkReaderTests.Run();
                RegionReaderTests.Run();
                ComboTests.Run();
                NoticeTests.Run();
                TencentTests.Run();
                LiveEngineTests.Run();
                IntradayTests.Run();
                Run(path);
                FeedTests(false);
                bool online=args.Contains("--online");
                string previous=Environment.GetEnvironmentVariable("STOCKRADAR_MARKET_OFFLINE");
                try
                {
                    Environment.SetEnvironmentVariable("STOCKRADAR_MARKET_OFFLINE","1");
                    ScannerHostTests.Run();
                }
                finally { Environment.SetEnvironmentVariable("STOCKRADAR_MARKET_OFFLINE",previous); }
                MarketTests(online);
                if (args.Contains("--online"))
                {
                    TencentTests.Live();
                    FeedTests(true);
                }
                Console.WriteLine("StockRadar UI tests passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message);
                Console.Error.WriteLine(ex.StackTrace);
                return 1;
            }
            finally
            {
                foreach (Window window in app.Windows.Cast<Window>().ToArray())
                    if (window.IsVisible) window.Close();
                app.Shutdown();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
