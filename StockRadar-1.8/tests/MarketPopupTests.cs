using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal static partial class UiTests
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        // Scanner controls are built at runtime, outside the XAML namescope.
        static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if (child is T) yield return (T)child;
                foreach (var item in Visuals<T>(child)) yield return item;
            }
        }

        static void PressMarket(Window main,string name)
        {
            Layout(main);
            var btn=Visuals<Button>(main).SingleOrDefault(b=>b.Name==name);
            Check(btn!=null && btn.IsVisible && btn.IsEnabled,"Missing or inactive scanner button: "+name);
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
        }

        // Use the real offline worker to persist the rules. Only the incoming batch is synthetic.
        static MarketReport CheckMarketPopups(Radar ui,Preferences settings)
        {
            var main=ui.Window;
            var rules=ui.report.Config.Rules;
            Check(!rules.Any(r=>r.Popup),"Unexpected market popup opt-in");
            ui.Navigate(1); ui.editMarket=true; ui.Navigate(1);
            PressMarket(main,"MarketPreview");
            var preview=ToolWindow(main);
            Capture(preview,"market-preview");
            preview.Close();
            var history=ui.scanner.Request("events").Result;
            var pending=ui.scanner.Request("popups").Result;
            Check(history.Error==null && history.Events!=null && history.Events.Length==0 &&
                pending.Error==null && pending.PopupCount==0,"Preview polluted scanner records or pending notifications");

            var master=Visuals<Button>(main).Single(b=>object.Equals(b.Content,"开启桌面弹窗"));
            Check(master.IsVisible && master.IsEnabled,"Missing master switch shortcut");
            master.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,master));
            Check(settings.Popup,"Master switch shortcut failed");
            PressMarket(main,"MarketEnabled0");
            Check(!Visuals<Button>(main).Single(b=>b.Name=="MarketPopup0").IsEnabled,
                "Disabled scanner rule still allowed popup selection");
            PressMarket(main,"MarketEnabled0");
            PressMarket(main,"MarketPopup0");
            PressMarket(main,"MarketPopup2");
            Check(!rules.Any(r=>r.Popup),"Draft popup selection applied before save");
            PressMarket(main,"MarketSave");
            Until(main,()=>ui.report.Config.Rules[0].Popup && ui.report.Config.Rules[2].Popup,"Save market popup rules");
            var saved=ui.scanner.Request("state").Result;
            Check(saved.Error==null && saved.Config!=null,"Could not read saved rules");
            rules=saved.Config.Rules;
            Check(rules[0].Enabled && rules[0].Popup && rules[2].Enabled && rules[2].Popup &&
                rules.Count(r=>r.Popup)==2,"Saved selection does not match the switches");
            Capture(main,"market-rules");
            double width=main.Width, height=main.Height;
            main.Width=main.MinWidth; main.Height=main.MinHeight;
            Capture(main,"market-compact");
            main.Width=width; main.Height=height;
            ui.Navigate(0);

            string stamp=ui.BeijingNow().ToString("yyyy-MM-dd HH:mm:ss");
            var first=new MarketEvent {ID=rules[0].ID, Time=stamp, Code="sh603999", Name="云岚科技",
                Price=38.06, Rule="股价上穿 MA20", Source="模拟测试"};
            var second=new MarketEvent {ID=rules[2].ID, Time=stamp, Code="sz301999", Name="星禾智造",
                Price=53.19, Rule="主力净流入 ≥ 3 亿元", Source="模拟测试"};
            // Same displayed rule text as the first hit, different ID and no popup selection.
            var muted=new MarketEvent {ID=rules[3].ID, Time=stamp, Code="sz301998", Name="静音测试",
                Price=12.31, Rule=first.Rule, Source="模拟测试"};
            var batch=new MarketReport {Events=new[] {muted,first,second},PopupCount=3};
            ui.ReceiveMarketPopups(new MarketReport {Events=new[] {muted},PopupCount=1});
            Check(ui.marketToast==null,"Unselected rule produced a toast");
            settings.Popup=false;
            ui.ReceiveMarketPopups(batch);
            Check(ui.marketToast==null,"Master popup switch ignored");
            settings.Popup=true;
            int originalCount=settings.LiveStocks.Count;
            main.WindowState=WindowState.Minimized;
            Layout(main);
            var before=GetForegroundWindow();
            ui.ReceiveMarketPopups(batch);
            var popup=ToolWindow(main);
            var after=GetForegroundWindow();
            Check(after!=new System.Windows.Interop.WindowInteropHelper(popup).Handle,"Popup took foreground focus");
            Console.WriteLine("Foreground stayed on the previous window: "+(after==before));
            Check(popup==ui.marketToast && popup.Topmost && !popup.ShowActivated && !popup.ShowInTaskbar &&
                main.WindowState==WindowState.Minimized,"Market alert restored the app or requested focus");
            var text=string.Join(" ",Visuals<TextBlock>(popup).Select(t=>t.Text));
            Check(text.Contains(first.Name) && text.Contains(second.Name) && !text.Contains(muted.Name),
                "Incorrect batch filtering or merging");
            Check(text.Contains("共 2 条"),"Popup count included a muted rule");
            Capture(popup,"market-popup");
            Check(settings.LiveStocks.Count==originalCount,"Popup modified the watchlist");
            var extra=new MarketEvent {ID=first.ID,Time=stamp,Code="sh603998",Name="测试新股",Price=23,Rule=first.Rule};
            ui.ReceiveMarketPopups(new MarketReport { Events=new[]{extra},PopupCount=1 });
            Check(ui.marketToast==popup && Application.Current.Windows.Count==2,"A second alert window was created");
            PressMarket(popup,"OpenMarketSignals");
            Check(ui.marketToast==null && ui.showMarketEvents && main.WindowState!=WindowState.Minimized,
                "Cannot open market signals from the notification");
            ui.ReceiveMarketPopups(batch);
            Check(ui.marketToast==null,"Repeated batch produced another popup");
            ui.Navigate(0);
            Layout(main);
            Click(ui,"Pause");
            // Use a new symbol here so duplicate suppression cannot mask pause or mode errors.
            var late=new MarketEvent {ID=first.ID, Time=stamp, Code="sz301997", Name="模拟新材",
                Price=27.55, Rule=first.Rule, Source=first.Source};
            var lateBatch=new MarketReport {Events=new[] {late},PopupCount=1};
            ui.ReceiveMarketPopups(lateBatch);
            Check(ui.marketToast==null,"Paused scan produced a toast");
            Console.WriteLine("Market popup selection, preview, minimized delivery, filtering and pause passed.");
            return lateBatch;
        }
    }
}
