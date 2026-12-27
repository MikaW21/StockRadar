using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace StockRadar
{
    internal static partial class UiTests
    {
        static void CheckSignalWindow(Radar ui)
        {
            var original=ui.report;
            var main=ui.Window;
            string[] names={"云岚科技","星禾智造","青云新材","远帆股份","超出条数"};
            string[] rules={"股价上穿 MA20","主力净流入 ≥ 3 亿元","KD 底背离","低位放量 ≥ 2 倍","隐藏"};
            var samples=names.Select((name,i)=>new MarketEvent{
                Name=name,Code="sz00000"+(i+1),Price=38.15+i,Rule=rules[i],Time="2026-12-21 10:2"+(9-i)+":10"
            }).ToArray();
            try
            {
                ui.report=new MarketReport{Events=samples,DayEvents=5,Latest="2026-12-21 10:29:21",Session="模拟测试"};
                ui.ToggleSignalWindow();
                var w=ToolWindow(main);
                Check(w==ui.signalWindow && w.Topmost && !w.ShowActivated && !w.ShowInTaskbar &&
                    GetForegroundWindow()!=new WindowInteropHelper(w).Handle,"Signal window requested focus");
                var text=string.Join(" ",Visuals<TextBlock>(w).Select(t=>t.Text));
                Check(text.Contains(names[0]) && text.Contains(names[3]) && !text.Contains(names[4]) &&
                    text.Contains("000001") && text.Contains("10:29:10") && text.Contains("10:29:21") &&
                    text.Contains(rules[2]) && text.Contains("今日 5 条"),"Unexpected signal preview or timestamps");
                Check(Visuals<Button>(w).Count(b=>b.IsEnabled && object.Equals(b.Content,"复制代码"))==4,
                    "Missing six-digit copy actions");
                Capture(w,"signal-window");
                var ai=Visuals<Button>(w).First(b=>b.Name=="EventAi");
                CheckButtonArea(w,ai);
                ai.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,ai));
                Check(ui.AiData.SelectedEvent && ui.AiData.Alert.Contains("10:29:10"),"Signal chose another event");
                ui.AiWindow.Close();
                ui.ToggleSignalWindow();
                Check(!w.IsVisible && ui.signalWindow==null,"Toggle did not close signal window");

                ui.report=new MarketReport{Paused=true};
                ui.ToggleSignalWindow();
                w=ToolWindow(main);
                text=string.Join(" ",Visuals<TextBlock>(w).Select(t=>t.Text));
                Check(text.Contains("监控已暂停") && text.Contains("暂无市场信号"),"Missing paused or empty state");
                ui.report=original;
                PressMarket(w,"SignalHistory");
                Check(ui.showMarketEvents && w.IsVisible,"Cannot reach market history from signal window");
                Console.WriteLine("Signal window, no activation, timestamps, empty state and history link passed.");
            }
            finally
            {
                ui.CloseSignalWindow();
                ui.report=original;
                ui.Navigate(0);
            }
        }
    }
}
