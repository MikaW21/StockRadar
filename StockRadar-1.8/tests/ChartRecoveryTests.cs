using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace StockRadar
{
    internal static partial class UiTests
    {
        static void CheckChartRecovery(Radar ui,MarketRow row)
        {
            var main=ui.Window;
            var clock=ui.BeijingNow;
            var now=clock();
            var overlay=ui.Find<Grid>("Overlay");
            Func<bool> cached=()=>Visuals<Button>(overlay).Any(b=>b.Name=="PreviousChart" && b.IsVisible);
            var day=new MarketReport{ Source="东方财富 · 前复权 · 手数折股",Bars=new[]{
                new MarketBar{Time="2025-01-02",Open=10,High=11,Low=9.9,Close=10.50,Volume=4800},
                new MarketBar{Time="2025-01-03",Open=10.6,High=11,Low=9.9,Close=10.65,Volume=5200}
            }};
            var minute=new MarketReport{ Source="腾讯 · 不复权",Bars=new[]{
                new MarketBar{Time="2025-01-03 09:35",Open=10.6,High=10.8,Low=10.6,Close=10.65,Volume=325}
            }};
            var problem=new MarketReport{Error="K 线获取失败。离线模拟"};
            bool broken=false;
            try
            {
                ui.BeijingNow=()=>now;
                ui.ChartReader=(code,period)=>Task.FromResult(broken?problem:period=="day"?day:minute);
                ui.ShowCandles(row); Layout(main);
                Check(ui.candles==day.Bars && !cached(),"Initial chart unavailable");
                PressMarket(main,"CandleAi");
                var desk=ui.AiWindow;
                Until(desk,()=>ui.AiData!=null && ui.AiData.Chart.Contains("日 K") &&
                    ((Button)desk.FindName("Evidence")).IsEnabled,"Daily preview");
                PressMarket(desk,"Evidence");
                PressMarket(desk,"Return");
                ui.LoadCandles(2); Layout(main);
                Check(ui.AiData.Chart.Contains("日 K") && !ui.AiData.Chart.Contains("5 分"),"Unreviewed chart replaced pinned day bars");
                Until(desk,()=>((Button)desk.FindName("Reload")).IsEnabled,"Chart reload ready");
                PressMarket(desk,"Reload");
                Until(desk,()=>ui.AiData.Chart.Contains("5 分") && ui.AiData.Chart.Contains("325"),"Switch pinned day to five minutes");
                desk.Close();
                broken=true;
                ui.LoadCandles(0); Layout(main);
                Check(cached() && ui.candles==null && !ui.candlePlot.IsVisible,"History substituted without confirmation");
                Capture(main,"chart-recovery");
                PressMarket(main,"PreviousChart"); Layout(main);
                Check(ui.candles==day.Bars && ui.candlePlot.IsVisible &&
                    Visuals<TextBlock>(overlay).Any(t=>t.IsVisible && t.Text.Contains("历史缓存") && t.Text.Contains("2025-01-03")),
                    "Cached data lacked a visible source or timestamp");
                PressMarket(main,"CandleAi");
                Until(main,()=>ui.AiData!=null && ui.AiData.Chart.Contains("历史缓存") && ui.AiData.Chart.Contains("2025-01-03"),
                    "AI preview did not disclose cached bars");
                ui.AiWindow.Close();
                ui.LoadCandles(1); Layout(main);
                Check(!cached() && ui.candles==null,"Cross-period cache");
                ui.CloseOverlay();
                ui.ShowCandles(new MarketRow{Code="sh600519",Name="测试标的"}); Layout(main);
                Check(!cached() && ui.candles==null,"Cross-symbol cache");
                ui.CloseOverlay();
                ui.ShowCandles(row); Layout(main);
                Check(cached(),"Same symbol missing");
                now=now.AddMinutes(31);
                PressMarket(main,"PreviousChart"); Layout(main);
                Check(!cached() && ui.candles==null,"Expired history displayed");
                broken=false;
                PressMarket(main,"RetryChart"); Layout(main);
                Check(ui.candles==day.Bars && !cached(),"Retry failed");
                var gate=new TaskCompletionSource<MarketReport>();
                ui.ChartReader=(code,period)=>gate.Task;
                ui.LoadCandles(2);
                ui.CloseOverlay();
                gate.SetResult(minute); Layout(main);
                Check(ui.candles==null && ui.candlePlot==null,"Late chart re-opened an overlay");
                Console.WriteLine("Chart recovery passed: manual replay, source, AI period pin, freshness, retry, symbols and late return.");
            }
            finally
            {
                ui.BeijingNow=clock;
                ui.ChartReader=null;
                if(ui.AiWindow!=null) ui.AiWindow.Close();
                ui.CloseOverlay();
            }
        }
    }
}
