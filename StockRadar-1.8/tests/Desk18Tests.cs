using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace StockRadar
{
    internal static partial class UiTests
    {
        // These are WPF routed events on isolated windows. They never type into
        // another application, use the clipboard, or navigate to a provider.
        static void DeskKeyPress(Window main,UIElement target,Key key)
        {
            var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(main),
                Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            target.RaiseEvent(e);
            Check(e.Handled,"Unrecognised key "+key);
            Layout(main);
        }

        static void CheckDeskLayout(Radar ui,string path)
        {
            var w=ui.Window;
            DateTime date=new DateTime(2026,1,8);
            int[] minutes={565,570,630,690,730,780,840,900,915};
            double[] x={0,0,.25,.5,.5,.5,.75,1,1};
            for(int n=0;n<x.Length;n++)
                Check(PriceChart.SessionFraction(date.AddMinutes(minutes[n]))==x[n],"Session axis "+minutes[n]);

            var rows=ui.Find<StackPanel>("Rows");
            var symbols=rows.Children.Cast<Border>().Select(b=>(Stock)b.Tag).ToArray();
            Check(symbols.Length>=8,"Board test needs two pages");
            var originalHeight=((Border)rows.Children[0]).Height;
            foreach(var key in new[]{"DeskFour","DeskSingle","DeskTheme","DeskDensity"})
                CheckButtonArea(w,ui.Find<Button>(key));
            Click(ui,"DeskFour");Layout(w);
            Check(ui.deskCompare && ui.boardStocks.SequenceEqual(symbols.Take(4)) &&
                  !ui.Find<Grid>("DeskQuote").IsVisible && !ui.Find<Button>("BoardBefore").IsEnabled,"First comparison page");
            Capture(w,"four-sim");
            DeskKeyPress(w,w,Key.PageDown);
            Check(ui.boardStocks.SequenceEqual(symbols.Skip(4).Take(4)) && !ui.Find<Button>("BoardAfter").IsEnabled,"Next four stocks");
            Click(ui,"BoardBefore");
            Click(ui,"BoardAfter");
            ui.SelectTile(1,true);
            Check(!ui.deskCompare && ui.Find<TextBlock>("StockCode").Text.Contains(symbols[5].Code),"Open comparison tile");
            Click(ui,"DeskFour");
            var search=ui.Find<TextBox>("Search");
            search.Text=symbols[2].Code;
            Check(ui.boardStocks[0]==symbols[2] && ui.boardStocks.Skip(1).All(stock=>stock==null),"Filtered comparison retains old tiles");
            search.Text="zzzzzzz";
            Check(ui.boardStocks.All(stock=>stock==null),"Empty comparison retains old tiles");
            Click(ui,"Watched");
            DeskKeyPress(w,w,Key.Escape);
            Check(!ui.deskCompare,"Escape from comparison");
            Select(ui,symbols[0],symbols[0].Code);
            Click(ui,"DeskTheme");Click(ui,"DeskDensity");Layout(w);
            Check(((Border)rows.Children[0]).Height<originalHeight,"Row height unchanged");
            var layout=ui.Find<Grid>("Workspace");
            var split=ui.Find<GridSplitter>("DeskSplit");
            layout.ColumnDefinitions[0].Width=new GridLength(38,GridUnitType.Star);
            layout.ColumnDefinitions[2].Width=new GridLength(62,GridUnitType.Star);
            Layout(w);
            split.RaiseEvent(new DragCompletedEventArgs(0,0,false){RoutedEvent=Thumb.DragCompletedEvent});
            var loaded=new Preferences(path);
            Check(loaded.Load(new Engine()) && !loaded.View.Night && loaded.View.Dense &&
                  Math.Abs(loaded.View.ListPercent-38)<=1,"Preferences after resizing and switching the theme");
            split.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=Control.MouseDoubleClickEvent});
            Check(loaded.Load(new Engine()) && loaded.View.ListPercent==44,"Reset splitter");
            Click(ui,"DeskDensity");Click(ui,"DeskTheme");
            Layout(w);
            Console.WriteLine("Desk passed: intraday axis, board paging, empty filters, opening, theme, row height and divider persistence.");
        }

        static void CheckMarketKeys(Radar ui)
        {
            var w=ui.Window;
            var list=ui.marketBody;
            Func<Border> top=()=>(Border)list.Children[0];
            Func<Border> bottom=()=>(Border)list.Children[list.Children.Count-1];
            DeskKeyPress(w,list,Key.Home);
            var selected=top().Background.ToString();
            Check(selected!=bottom().Background.ToString(),"Select first scanner row");
            DeskKeyPress(w,list,Key.End);
            Check(bottom().Background.ToString()==selected && top().Background.ToString()!=selected,"Select last scanner row");
            DeskKeyPress(w,list,Key.Escape);
            DeskKeyPress(w,list,Key.Home);
            // Rows can be rebuilt between key presses. Open the menu on the
            // current visible row, then explicitly deliver a scan while open.
            var first=top();
            var grid=(Grid)first.Child;
            grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                {RoutedEvent=UIElement.MouseRightButtonUpEvent});
            var menu=ui.activeMarketMenu;
            Check(menu!=null && menu.IsOpen && menu.PlacementTarget==grid,"Scanner context menu missing");
            try
            {
                ui.RenderMarket();
                ui.RenderMarket();
                Layout(w);
                Check(menu.IsOpen && menu.IsVisible && top()==first && grid.IsVisible,"Refresh dismissed the selected stock");
                var entries=menu.Items.OfType<MenuItem>().Select(m=>Convert.ToString(m.Header)).ToList();
                Check(entries.Any(x=>x.Contains(((MarketRow)first.Tag).Code.ToUpperInvariant())) &&
                    entries.Contains("AI 解读") && entries.Contains("查看 K 线") && entries.Contains("复制六位代码") &&
                    entries.Contains("东方财富行情") && entries.Contains("同花顺资料"),"Scanner context targets");
            }
            finally {menu.IsOpen=false;}
            Until(w,()=>ui.activeMarketMenu==null && top()!=first,"Repaint postponed scanner data on menu close");
            DeskKeyPress(w,list,Key.Home);
            DeskKeyPress(w,list,Key.Enter);
            Check(ui.candlePlot!=null,"Market Enter did not open a chart");
            ui.CloseOverlay();
            Console.WriteLine("Market keys and per-symbol context menu passed.");
        }

        static void CheckInlineChart(Radar ui,Preferences settings)
        {
            var w=ui.Window;
            var h=w.Height;
            var width=w.Width;
            var first=settings.LiveStocks[0];
            var next=settings.LiveStocks[1];
            var day=new MarketReport{Source="测试日线",Bars=new[]{
                new MarketBar{Time="2025-04-08",Open=10,High=11,Low=9.5,Close=10.40,Volume=4600},
                new MarketBar{Time="2025-04-09",Open=10.4,High=11,Low=10,Close=10.30,Volume=5600}
            }};
            var five=new MarketReport{Source="测试分钟",Bars=new[]{
                new MarketBar{Time="2025-04-09 09:35",Open=10.6,High=10.8,Low=10.6,Close=10.68,Volume=673}
            }};
            var pending=new TaskCompletionSource<MarketReport>();
            string sent=null;
            bool failed=false;
            int calls=0;
            ui.ChartReader=(code,period)=>{
                calls++;sent=code+" "+period;
                if(calls==1)return pending.Task;
                if(failed)return Task.FromResult(new MarketReport{Error="测试数据源暂不可用"});
                return Task.FromResult(period=="day"?day:five);
            };
            try
            {
                ui.Navigate(0);Layout(w);
                Select(ui,first,first.Code);
                DeskKeyPress(w,w,Key.F5);
                Until(w,()=>calls==1,"First inline request");
                Check(sent==first.Symbol+" day","Incorrect first request");
                ui.SelectPeriod(1);ui.SelectPeriod(2);
                Select(ui,next,next.Code);
                Check(ui.inlineSeries==null && !ui.Find<Button>("HomeAi").IsEnabled,"Old data while awaiting chart");
                pending.SetResult(day);
                Until(w,()=>ui.inlineSeries!=null,"New stock and interval");
                Check(calls==2 && sent==next.Symbol+" 5" && ui.inlineSeries==five &&
                      ui.Find<TextBlock>("DeskSource").Text.Contains("09:35"),"Outdated chart overwrote new stock");
                Click(ui,"HomeK");Layout(w);
                Check(ui.candles==five.Bars && sent==next.Symbol+" 5" && calls==2 && ui.candlePlot.Night,
                    "Expanded chart changed its interval, theme, or sent a duplicate request");
                DeskKeyPress(w,w,Key.Left);
                Check(ui.candlePlot.inspected==0,"Single bar navigation");
                ui.CloseOverlay();
                Click(ui,"HomeAi");
                Until(w,()=>ui.AiData!=null && ui.AiData.Symbol==next.Symbol &&
                     ui.AiData.Chart.Contains("5 分") && ui.AiData.Chart.Contains("673"),"Inline evidence");
                PressMarket(ui.AiWindow,"Evidence");PressMarket(ui.AiWindow,"Return");
                ui.SelectPeriod(0);
                Until(w,()=>ui.inlineSeries==day,"Daily chart");
                Check(ui.AiData.Chart.Contains("5 分"),"Preview changed without refresh");
                int before=calls;
                Click(ui,"HomeK");Layout(w);
                DeskKeyPress(w,w,Key.Home);
                Check(ui.candlePlot.inspected==0 && calls==before,"First candle without extra request");
                DeskKeyPress(w,w,Key.Right);
                Check(ui.candlePlot.inspected==1,"Next candle");
                DeskKeyPress(w,w,Key.Left);
                Check(ui.candlePlot.inspected==0,"Previous candle");
                DeskKeyPress(w,w,Key.End);
                Check(ui.candlePlot.inspected==1,"Latest candle");
                ui.CloseOverlay();
                PressMarket(ui.AiWindow,"Reload");
                Until(w,()=>ui.AiData.Chart.Contains("日 K"),"Reload pinned chart evidence");
                ui.AiWindow.Close();
                w.Width=988;w.Height=580;Layout(w);
                foreach(var key in new[]{"HomeK","HomeAi","HomeOfficial","DeskTheme","DeskDensity"})
                    CheckButtonArea(w,ui.Find<Button>(key));
                var tabs=ui.Find<StackPanel>("PeriodTabs").Children.OfType<Button>().ToList();
                Check(tabs.Count==7,"Unexpected chart interval count");
                foreach(var key in tabs)CheckButtonArea(w,key);
                Capture(w,"desk-small");
                w.Width=width;w.Height=h;Layout(w);
                failed=true;Click(ui,"PeriodRefresh");
                Until(w,()=>ui.Find<Button>("DeskRetry").IsVisible,"Inline failure and retry");
                Check(ui.inlineSeries==null && !ui.Find<Grid>("DeskBars").IsVisible,"Stale data on failed refresh");
                failed=false;Click(ui,"DeskRetry");
                Until(w,()=>ui.inlineSeries==day,"Inline recovery");
                Click(ui,"Pause");ui.SelectPeriod(2);Layout(w);
                Check(ui.inlineSeries==null && !ui.Find<Button>("DeskRetry").IsVisible,"Paused chart");
                Click(ui,"Pause");
                Until(w,()=>ui.inlineSeries==five,"Resume pending chart");
                DeskKeyPress(w,w,Key.F5);
                Check(ui.inlineSeries==null && ui.deskPeriod==-1 && ui.Find<Grid>("Plot").IsVisible,"Return to intraday");
                Console.WriteLine("Inline charts passed: late stock / interval, full chart, evidence pin, retry, resume, small screen.");
            }
            finally
            {
                pending.TrySetResult(day);
                ui.ChartReader=null;
                if(ui.AiWindow!=null)ui.AiWindow.Close();
                ui.CloseOverlay();
                w.Width=width;w.Height=h;
                ui.SelectPeriod(-1);
                ui.Navigate(4);Layout(w);
            }
        }

        static void CaptureDesk(Radar ui)
        {
            var w=ui.Window;
            Click(ui,"DeskFour");
            Capture(w,"desk-four");
            Click(ui,"DeskSingle");Click(ui,"DeskTheme");Click(ui,"DeskDensity");
            Capture(w,"desk-light");
            Click(ui,"DeskTheme"); Click(ui,"DeskDensity");
            ui.SelectPeriod(0);
            for(int i=0;i<2;i++)
            {
                Until(w,()=>ui.inlineSeries!=null || ui.Find<Button>("DeskRetry").IsVisible,"Inline day bars",35000);
                if(ui.inlineSeries!=null)break;
                if(i==0)Click(ui,"DeskRetry");
            }
            Check(ui.inlineSeries!=null && ui.inlineSeries.Bars.Length>0,"Online inline chart unavailable");
            Capture(w,"desk-daily");
            ui.SelectPeriod(-1);
        }
    }
}
