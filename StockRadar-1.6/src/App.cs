using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("StockRadar 股市雷达")]
[assembly: AssemblyProduct("StockRadar")]
[assembly: AssemblyVersion("1.6.0.0")]

namespace StockRadar
{
    public static class App
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int state);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var single = new System.Threading.Mutex(true,@"Local\StockRadar.Desktop.1.6",out first))
            using (var wake = new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\StockRadar.Show.1.6"))
            {
                if (!first)
                {
                    wake.Set();
                    foreach(var p in System.Diagnostics.Process.GetProcesses())
                        using (p)
                        {
                            try
                            {
                                if (!p.MainWindowTitle.StartsWith("StockRadar 股市雷达 1.6")) continue;
                                if (IsIconic(p.MainWindowHandle)) ShowWindowAsync(p.MainWindowHandle,9);
                                SetForegroundWindow(p.MainWindowHandle); break;
                            } catch (InvalidOperationException) { }
                        }
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                try
                {
                    var ui = new Radar(new Preferences());
                    var restore=System.Threading.ThreadPool.RegisterWaitForSingleObject(wake,(s,timeout)=>
                        app.Dispatcher.BeginInvoke(new Action(ui.RestoreDesktop)),null,-1,false);
                    try { app.Run(ui.Window); } finally { restore.Unregister(null); }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.GetBaseException().Message, "StockRadar 运行错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { single.ReleaseMutex(); }
            }
        }
    }

    internal partial class Radar
    {
        internal readonly Window Window;
        internal readonly Engine engine = new Engine();
        readonly Preferences prefs;
        readonly PriceChart chart = new PriceChart();
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer banner = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        readonly List<Button> tabs = new List<Button>();
        readonly List<Signal> simAlerts = new List<Signal>(), liveAlerts = new List<Signal>();
        List<Signal> alerts { get { return Real ? liveAlerts : simAlerts; } }
        bool Real { get { return prefs.Live; } }
        List<Stock> Stocks { get { return Real ? prefs.LiveStocks : engine.Stocks; } }
        List<Rule> Rules { get { return Real ? prefs.LiveRules : engine.Rules; } }
        string ModeLabel { get { return Real ? "腾讯行情" : "模拟行情"; } }
        readonly string[] scopes = { "当前股票", "自选股", "列表全部", "当前 + 自选" };
        readonly string[] pages = { "行情监控", "预警策略", "预警记录", "设置", "市场扫描", "热门与资金" };
        Stock current;
        bool paused;
        int page;
        DateTime update = DateTime.Now;

        const string Blue = "#2465EA", Ink = "#19283F", Muted = "#697B93", Pale = "#EAF2FF", Red = "#DB3B49", Green = "#058461", Line = "#EAF0F7";
        const string Star = "M12,2 L15.2,8.5 22.4,9.5 17.2,14.5 18.4,21.7 12,18.2 5.6,21.7 6.8,14.5 1.6,9.5 8.8,8.5 Z";
        const string Arrow = "M5,9 L12,16 19,9";
        const string Bolt = "M14,2 L4,14 11,14 10,22 20,9 13,9 Z";
        const string Pop = "M3,5 H21 V19 H3 Z M12,11 H18 V16 H12 Z";
        const string Cross = "M6,6 L18,18 M18,6 L6,18";
        const string CopyIcon = "M9,9 H21 V21 H9 Z M5,15 H3 V3 H15 V5";
        static readonly Dictionary<string, Brush> palette = new Dictionary<string, Brush>();

        static Brush B(string color)
        {
            Brush value;
            if (!palette.TryGetValue(color, out value))
            {
                value = (Brush)new BrushConverter().ConvertFromString(color);
                value.Freeze();
                palette.Add(color, value);
            }
            return value;
        }
        static string rising=Red, falling=Green;
        static string Sign(double change) { return change > 0 ? rising : change < 0 ? falling : Muted; }
        static string Pct(double val) { return val.ToString("+0.00;-0.00;0.00") + "%"; }
        internal T Find<T>(string name) where T : class { return (T)Window.FindName(name); }
        Button Btn(string id) { return Find<Button>(id); }
        TextBlock Label(string id) { return Find<TextBlock>(id); }
        StackPanel Stack(string id) { return Find<StackPanel>(id); }
        static TextBlock Txt(string text, double size = 14, string color = Ink, bool bold = false)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = B(color),
                FontWeight = bold ? FontWeights.DemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        }
        static StackPanel H(params UIElement[] items)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in items) panel.Children.Add(item);
            return panel;
        }
        static Viewbox Icon(string data, string color, double size = 18, bool filled = false)
        {
            var layer = new Canvas { Width = 24, Height = 24 };
            layer.Children.Add(new Path { Data = Geometry.Parse(data), Stroke = B(color), StrokeThickness = 1.85,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Fill = filled ? B(color) : Brushes.Transparent });
            return new Viewbox { Width = size, Height = size, Child = layer, VerticalAlignment = VerticalAlignment.Center };
        }
        static StackPanel WithIcon(string path, string text, string color, bool arrow = false, double size = 17)
        {
            var result = H();
            if (path != null)
            {
                var icon = Icon(path, color, size);
                icon.Margin = new Thickness(0,0,6,0);
                result.Children.Add(icon);
            }
            result.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            if (arrow)
            {
                var caret = Icon(Arrow, color, 14);
                caret.Margin = new Thickness(5,1,0,0);
                result.Children.Add(caret);
            }
            return result;
        }
        Button ActionButton(object content, Action action, string style = null)
        {
            var btn = new Button { Content = content, Style = (Style)Window.FindResource(style == null ? (object)typeof(Button) : style) };
            btn.Click += delegate { action(); };
            return btn;
        }
        void Bind(string name, Action action) { Btn(name).Click += delegate { action(); }; }
        void Say(string msg)
        {
            banner.Stop();
            Label("Message").Text = msg;
            Find<Border>("Banner").Visibility = Visibility.Visible;
            banner.Start();
        }
        void Save() { if (!prefs.Save(engine)) Say("本次更改已生效，但无法保存到本机"); }
        void Menu(Button target, string[] choices, int selected, Action<int> select, string title = null, Func<int,bool> enabled = null)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                FontFamily = Window.FontFamily, FontSize = 14, MinWidth = 160 };
            if (title != null)
                menu.Items.Add(new MenuItem { Header = title, IsEnabled = false, Padding = new Thickness(5,7,14,7) });
            for (int k = 0; k < choices.Length; k++)
            {
                int i = k;
                var item = new MenuItem { Header = choices[i], IsChecked = i == selected,
                    IsEnabled = enabled == null || enabled(i), Padding = new Thickness(5,7,14,7) };
                item.Click += delegate { select(i); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        internal Radar(Preferences settings, bool enableScanner = true)
        {
            scannerEnabled = enableScanner;
            prefs = settings;
            bool loaded = prefs.Load(engine);
            current = Stocks.FirstOrDefault(s => s.Watched) ?? Stocks[0];
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            SetupFrame();
            Find<Grid>("Plot").Children.Add(chart);
            SetupQuotes();
            SetupModes();
            SetupMarket();
            SetupDesktop();
            SetupIntegration();
            Bind("Pause", Toggle);
            Bind("Scope", () => Menu(Btn("Scope"), scopes, prefs.Scope, i => { prefs.Scope = i; Status(); Save(); }));
            Btn("Test").Content = WithIcon(Bolt, "模拟预警", "White", true);
            Btn("Float").Content = WithIcon(Pop, "悬浮窗", Ink);
            Bind("Float", () => ShowMini(current));
            Bind("Test", () => TestMenu(Btn("Test")));
            Bind("FirstTest", () => TestMenu(Btn("FirstTest")));
            Bind("AllAlerts", () => Navigate(2));
            Bind("Copy", () => CopyCode(current));
            Btn("Copy").Content = Icon(CopyIcon, Muted);
            Bind("FavDetail", () => Favorite(current));
            banner.Tick += delegate { Find<Border>("Banner").Visibility = Visibility.Collapsed; banner.Stop(); };
            clock.Tick += delegate { Advance(); };
            Window.Closed += delegate { closed = true; epoch++; clock.Stop(); banner.Stop(); StopScanner(); CloseTools(); DisposeTray(); };
            Window.Loaded += delegate { StartClock(); StartScanner(); };
            Navigate(0);
            RefreshAlerts();
            if (!loaded) Say("无法读取设置，已使用默认值");
        }
        void SetupFrame()
        {
            var area = SystemParameters.WorkArea;
            Window.Width = Math.Min(area.Width, Window.Width);
            Window.Height = Math.Min(area.Height, Window.Height);
            WindowChrome.SetWindowChrome(Window, new WindowChrome { CaptionHeight = 54,
                ResizeBorderThickness = new Thickness(5), CornerRadius = new CornerRadius(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
            WindowChrome.SetIsHitTestVisibleInChrome(Stack("ChromeKeys"), true);
            WindowChrome.SetIsHitTestVisibleInChrome(Btn("MarketStatus"), true);
            using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
            {
                if (icon != null)
                {
                    Window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    Find<Image>("Logo").Source = Window.Icon;
                }
            }
            var keys = Stack("ChromeKeys");
            var min = ActionButton(Icon("M4,12 H20", Ink, 16), () => Window.WindowState = WindowState.Minimized);
            var max = ActionButton(Icon("M4,4 H20 V20 H4 Z", Ink, 15), () =>
                Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            var close = ActionButton(Icon(Cross, Ink, 19), Window.Close);
            min.ToolTip = "最小化"; max.ToolTip = "最大化 / 还原"; close.ToolTip = "退出";
            foreach (var key in new[] { min, max, close }) { key.Width = 38; key.Height = 34; keys.Children.Add(key); }
            Window.StateChanged += delegate {
                bool zoom = Window.WindowState == WindowState.Maximized;
                Find<Border>("Frame").Margin = zoom ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
                max.Content = Icon(zoom ? "M4,8 H16 V20 H4 Z M8,5 V4 H20 V16 H19" : "M4,4 H20 V20 H4 Z", Ink, 15);
            };
            for (int j = 0; j < pages.Length; j++)
            {
                int i = j;
                var tab = ActionButton(null, () => Navigate(i));
                tab.ToolTip = pages[i];
                tab.Margin = new Thickness(0,2,0,2);
                tab.Height = 43;
                tabs.Add(tab);
            }
            foreach (int i in new[] { 0,4,5,1,2,3 })
            {
                if (i==1 || i==3) Stack("Nav").Children.Add(new Border { Height=1,Margin=new Thickness(6,12,6,12),Background=B(Line) });
                Stack("Nav").Children.Add(tabs[i]);
            }
            Window.SizeChanged += delegate { ApplyScale(); PaintNavigation(); };
            Window.PreviewKeyDown += delegate(object sender, KeyEventArgs ev) {
                if (Find<Grid>("Overlay").IsVisible)
                {
                    if (ev.Key == Key.Escape) { CloseOverlay(); ev.Handled = true; }
                    return;
                }
                if (Find<Grid>("AddDialog").IsVisible)
                {
                    if (ev.Key == Key.Escape) { HideAdd(); ev.Handled = true; }
                    if (ev.Key == Key.Enter) { SubmitCode(); ev.Handled = true; }
                    if (ev.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) ev.Handled = true;
                    return;
                }
                if (ev.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    if (page >= 4) { marketSearch.Focus(); marketSearch.SelectAll(); ev.Handled = true; return; }
                    if (page==2 && showMarketEvents)
                    {
                        var history=Stack("Body").Children.OfType<EventHistory>().FirstOrDefault();
                        if(history!=null){ history.FocusSearch(); ev.Handled=true; return; }
                    }
                    Navigate(0); Find<TextBox>("Search").Focus(); Find<TextBox>("Search").SelectAll(); ev.Handled = true;
                }
                if (ev.Key == Key.Escape && page == 0) Find<TextBox>("Search").Clear();
            };
        }
        bool compactNav;
        void PaintNavigation()
        {
            int index = page;
            compactNav = Window.ActualWidth > 0 && Window.ActualWidth / appliedScale < 1150;
            ((Grid)Find<Border>("Frame").Child).ColumnDefinitions[0].Width = new GridLength(compactNav ? 64 : 154);
            Stack("SideFooter").Visibility = Visible(!compactNav);
            string[] symbols = {
                "M3,3 V21 H22 M6,15 L11,10 15,13 21,5",
                "M3,7 H7 M11,7 H21 M3,17 H13 M17,17 H21 M7,4 H11 V10 H7 Z M13,14 H17 V20 H13 Z",
                "M3,10 A9,9 0 1 1 4,17 M2,5 V10 H7 M12,7 V12 L16,14",
                "M9,3 L10,1.8 H14 L15,4 18,5 20,5 22,9 20,11 V13 L22,15 20,19 17,19 15,20 14,22 H10 L9,20 6,19 4,19 2,15 4,13 V11 L2,9 4,5 7,5 Z M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12",
                "M12,3 A9,9 0 1 0 21,12 M12,7 A5,5 0 1 0 17,12 M12,12 L21,3 M11,12 H13",
                "M4,20 V12 H8 V20 Z M10,20 V4 H14 V20 Z M16,20 V8 H20 V20 Z" };
            for (int i = 0; i < pages.Length; i++)
            {
                string tone = i == index ? Blue : "#48586F";
                tabs[i].Background = i == index ? B(Pale) : Brushes.Transparent;
                tabs[i].Foreground = B(tone);
                tabs[i].FontWeight = i == index ? FontWeights.DemiBold : FontWeights.Normal;
                tabs[i].Padding = new Thickness(compactNav ? 0 : 12,0,0,0);
                tabs[i].HorizontalContentAlignment = compactNav ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                tabs[i].Content = compactNav ? (object)Icon(symbols[i],tone,20) : WithIcon(symbols[i],pages[i],tone,false,19);
            }
        }
        internal void Navigate(int index,bool marketSection=false)
        {
            if (page != index || marketSection)
            {
                editMarket = marketSection && index==1 && Real;
                showMarketEvents = marketSection && index==2 && Real;
            }
            page = index;
            PaintNavigation();
            Find<Grid>("Home").Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<Grid>("Other").Visibility = Visible(page>0 && page<4);
            Find<Grid>("MarketPanel").Visibility = Visible(page>=4);
            Stack("Body").Children.Clear(); Stack("PageActions").Children.Clear();
            Find<ScrollViewer>("BodyScroll").ScrollToTop();
            Label("PageTitle").Text = pages[index];
            if (page>=4) ShowMarketPage();
            else if (page == 1) ShowRulePage();
            else if (page == 2) ShowEventPage();
            else if (page == 3) ShowSettings();
            else { Status(); RenderQuotes(); }
        }
        void Toggle()
        {
            paused = !paused;
            if (paused) { clock.Stop(); InvalidateRequests(); } else StartClock();
            if (Real) SyncScanPause();
            Status(); UpdateMini();
            if (Real) RenderQuotes();
        }
        void Status()
        {
            bool muted = !Rules.Any(r => r.Enabled) || (prefs.Scope == 1 && !Stocks.Any(s => s.Watched));
            Label("Running").Text = paused ? "已暂停" : muted ? "无预警" : "监控中";
            Label("Running").ToolTip = paused ? "已暂停自动刷新" : muted ? "请开启预警策略并检查预警范围" : "每 2 秒更新一次模拟行情";
            Find<System.Windows.Shapes.Ellipse>("Dot").Fill = B(paused || muted ? "#D89425" : "#10B184");
            Btn("Pause").Content = Icon(paused ? "M6,4 L20,12 6,20 Z" : "M6,5 H9 V19 H6 Z M15,5 H18 V19 H15 Z", paused ? Blue : Muted, 16, true);
            Btn("Pause").ToolTip = paused ? "继续" + ModeLabel : "暂停自动更新和预警";
            Btn("Scope").Content = WithIcon(null, scopes[prefs.Scope], Blue, true);
            Label("Updated").Text = "更新于  " + update.ToString("HH:mm:ss");
            if (Real) LiveStatus(muted);
        }
        void TestMenu(Button source)
        {
            if (Real) return;
            if (!engine.Rules.Any(r=>r.Enabled))
            {
                Navigate(1); Say("请先打开至少一条预警策略"); return;
            }
            var stock = current;
            Menu(source, engine.Rules.Select(r => r.Name + (r.Enabled ? "" : "（已关闭）")).ToArray(),
                -1, i => Demo(stock,i), "模拟 · " + stock.Name, i => engine.Rules[i].Enabled);
        }
        internal void Demo(Stock stock, int index)
        {
            if (Real || !engine.Stocks.Contains(stock)) return;
            update = DateTime.Now;
            Receive(engine.Trigger(stock, index, update), true);
            Redraw();
        }
        internal void Advance()
        {
            if (paused) return;
            if (Real) { Poll(); return; }
            update = DateTime.Now;
            Receive(engine.Tick(update, InScope), false);
            Redraw();
        }
        void Redraw()
        {
            if (page == 0) { Status(); RenderQuotes(); }
            UpdateMini();
        }
        void CopyCode(Stock s)
        {
            try { Clipboard.SetText(s.Code); Say((Real ? "已复制股票代码  " : "已复制模拟代码  ") + s.Code); }
            catch (System.Runtime.InteropServices.ExternalException) { Say("剪贴板忙，请稍后重试"); }
        }
    }
}
