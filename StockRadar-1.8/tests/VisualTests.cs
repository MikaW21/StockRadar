using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;

namespace StockRadar
{
    internal static partial class UiTests
    {
        // 只对本程序的可视树做命中测试，不移动鼠标，不向桌面发送输入。
        static void CheckButtonArea(Window window, Button button)
        {
            Check(button != null && button.IsVisible && button.IsEnabled, "Missing visible button");
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2,button.ActualHeight / 2),window);
            var hit = window.InputHitTest(center) as DependencyObject;
            Check(button.ActualWidth >= 32 && button.ActualHeight >= 20 && hit != null &&
                (button == hit || button.IsAncestorOf(hit)), "Clipped or obscured button: " + button.Name);
        }

        static ContextMenu CheckQuoteMenu(Radar ui,string key)
        {
            var anchor = ui.Find<Button>(key);
            CheckButtonArea(ui.Window,anchor);
            Click(ui,key);
            Layout(ui.Window);
            var menu = PresentationSource.CurrentSources.OfType<PresentationSource>()
                .Where(s => s.Dispatcher == ui.Window.Dispatcher && !s.IsDisposed && s.RootVisual != null)
                .SelectMany(s => Visuals<ContextMenu>(s.RootVisual))
                .FirstOrDefault(m => m.IsOpen && m.PlacementTarget == anchor);
            Check(menu != null,"Missing menu: " + key);
            return menu;
        }

        static void ChangeQuoteGroup(Radar ui,string title)
        {
            var menu = CheckQuoteMenu(ui,"Groups");
            try
            {
                var item = menu.Items.Cast<MenuItem>().Single(m=>Equals(m.Header,title) && m.IsEnabled);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
            }
            finally { menu.IsOpen = false; }
            Layout(ui.Window);
        }

        internal static void CheckVisualLayout()
        {
            string path = Path.Combine(Path.GetTempPath(),"StockRadar-visual-" + Guid.NewGuid().ToString("N") + ".xml");
            var settings = new Preferences(path) { Live=true, Popup=false };
            settings.View.Scale=130;
            settings.View.Font=2;
            var ui = new Radar(settings,false);
            var w = ui.Window;
            var now = new DateTime(2026,12,18,10,0,0);
            ui.BeijingNow = () => now;
            ui.FetchQuotes = codes => codes.Where((s,i) => i!=7).Select((s,i) => new QuoteSnapshot {
                Symbol=s, Name="界面测试"+i, Time=now, PreviousClose=10, High=10.5, Low=9.5,
                Price=i==0?10:i%2==0?10.2:9.8, Change=i==0?0:i%2==0?2:-2, VolumeRatio=1.23
            }).ToList();
            ui.FetchChart = (code,time) => new List<TimedPrice> { new TimedPrice { Time=time.AddMinutes(-1), Price=10 } };
            const string group="这个分组有八个字";
            var grouped = settings.LiveStocks[1];
            settings.View.Groups[grouped.Symbol]=group;
            try
            {
                w.ShowActivated=false;
                w.ShowInTaskbar=false;
                w.Width=988; w.Height=580;
                w.Show();
                Until(w,()=>grouped.QuoteTime == now,"Mock quotes for compact mode");
                Layout(w);
                Check(ui.Find<TextBlock>("GainCount").Text=="涨 3" && ui.Find<TextBlock>("EvenCount").Text=="平 1" &&
                    ui.Find<TextBlock>("LossCount").Text=="跌 3","Missing quote included in breadth");
                foreach (string key in new[]{"Import","AiButton","WorkspaceMode","RealMode","SimMode","HomeAi","HomeOfficial"})
                    CheckButtonArea(w,ui.Find<Button>(key));
                Check(WindowChrome.GetIsHitTestVisibleInChrome(ui.Find<Button>("AiButton")),"AI title button cannot be clicked");
                ChangeQuoteGroup(ui,group);
                Check(ui.Find<StackPanel>("Rows").Children.Count==1 &&
                    ui.Find<TextBlock>("StockCode").Text==grouped.Code && ui.Find<TextBlock>("LossCount").Text=="跌 1",
                    "Group filter and detail diverged");
                Capture(w,"compact-group");
                var official = CheckQuoteMenu(ui,"HomeOfficial");
                try
                {
                    // 仅核对菜单内容，绝不启动浏览器或使用剪贴板。
                    var list = official.Items.Cast<MenuItem>().Select(i=>Convert.ToString(i.Header)).ToArray();
                    Check(list[0].Contains(grouped.Symbol.ToUpperInvariant()) && list.Any(s=>s.Contains("东方财富")) &&
                        list.Any(s=>s.Contains("同花顺")),"Official quotes menu did not follow group");
                }
                finally { official.IsOpen=false; }
                ChangeQuoteGroup(ui,"全部自选");
                var search=ui.Find<TextBox>("Search");
                search.Text=settings.LiveStocks[2].Code;
                search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),Environment.TickCount,Key.Enter)
                    { RoutedEvent=Keyboard.PreviewKeyDownEvent });
                Check(ui.Find<TextBlock>("StockCode").Text==settings.LiveStocks[2].Code,"Search Enter did not select a quote");
                search.Clear();
                PressMarket(w,"LinkNavigation");
                Layout(w);
                Check(!settings.View.Advanced,"Opening linked settings changed workspace");
                foreach(var key in new[]{"BindWindow","TestLink","AllowEast","AllowTHS","AllowTDX","AllowYM"})
                    CheckButtonArea(w,Visuals<Button>(w).Single(b=>b.Name==key));
                Capture(w,"compact-link");
                ui.Navigate(0);
                w.Width=1290; w.Height=754;
                Layout(w);
                foreach(var key in new[]{"Groups","HomeOfficial","HomeAi","AiButton","Import"})
                    CheckButtonArea(w,ui.Find<Button>(key));
                Click(ui,"SimMode");
                Layout(w);
                Check(!ui.Find<Button>("HomeOfficial").IsVisible,"Official menu available for fictitious stocks");
                CheckButtonArea(w,ui.Find<Button>("HomeAi"));
                Check(ui.Find<Grid>("Plot").ActualHeight>0,"Chart collapsed under scaling");
                Console.WriteLine("Compact and scaled navigation, quote groups, breadth and official menu passed.");
            }
            finally
            {
                w.Close();
                if(File.Exists(path))File.Delete(path);
            }
        }
    }
}
