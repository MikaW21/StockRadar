using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal static partial class UiTests
    {
        static void CheckEventHistory(Radar ui)
        {
            var main=ui.Window;
            double width=main.Width, height=main.Height;
            var banner=ui.Find<Border>("Banner");
            var oldBanner=banner.Visibility;
            string[] codes={"sz000001","sh603999","sz301999","sh688888","sz300777","sh600036","sz000888","sh601999"};
            string[] names={"示例银行","云岚科技","星禾智造","青杉电子","辰光材料","示例金融","天际能源","云海工业"};
            string[] rules={"放量突破","均线金叉","股价上穿 MA20","低位放量","KD 底背离","主力资金流入","涨幅与换手率","均线金叉"};
            string[] details={"涨幅 4.2%  ·  成交量达到 5 日均量的 1.8 倍","MA5 上穿 MA20","价格由下向上穿越 20 日均线",
                "成交量达到 10 日均量的 2.1 倍","价格创新低，K 值高于前低","净流入达到 3,500 万元","涨幅 3.2%  ·  换手率 5.6%","MA10 上穿 MA30"};
            var samples=Enumerable.Range(0,500).Select(i=>new MarketEvent {
                Code=codes[i%8],Name=names[i%8],Rule=rules[i%8],Source="示例数据",Detail=details[i%8],
                Price=Math.Round(11.32+(i*11.37)%72,2),Time=new DateTime(2026,12,18,14,48,32)
                    .AddMinutes(-i%25).AddDays(-(i/25)).ToString("yyyy-MM-dd HH:mm:ss")
            }).ToArray();
            try
            {
                ui.Navigate(2,true);
                // Keep the empty offline worker snapshot from overwriting the synthetic page.
                ui.showMarketEvents=false;
                banner.Visibility=System.Windows.Visibility.Collapsed;
                Layout(main);
                var view=ui.Find<StackPanel>("Body").Children.OfType<Radar.EventHistory>().Single();
                var field=Visuals<TextBox>(view).Single(t=>t.Name=="EventSearch");
                var rows=Visuals<StackPanel>(view).Single(s=>s.Name=="EventRows");
                var save=Visuals<Button>(main).Single(b=>b.Name=="EventExport");
                view.Refresh(samples);
                Layout(main);
                Check(rows.Children.Count==25 && view.Results.Length==500,"Expected 25 rows and 500 events");
                var head=rows.Children[0];
                view.Refresh(samples.ToArray());
                Check(rows.Children[0]==head,"Unchanged snapshot replaced rows");
                PressMarket(main,"EventNext");
                Check(rows.Children.Count==25 && rows.Children[0]!=head,"Event paging");
                PressMarket(main,"EventPrevious");
                view.PickDay("2026-12-18");
                Capture(main,"event-history");
                main.Width=main.MinWidth;main.Height=main.MinHeight;
                Capture(main,"event-history-compact");
                var ai=Visuals<Button>(view).First(b=>b.Name=="EventAi");
                CheckButtonArea(main,ai);
                ai.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,ai));
                Layout(ui.AiWindow);
                Check(ui.AiData.SelectedEvent && ui.AiData.Symbol==samples[0].Code &&
                    ui.AiData.Alert.Contains(samples[0].Time) && !ui.AiData.Facts.Contains(samples[0].Rule) &&
                    ((TextBox)ui.AiWindow.FindName("Question")).Text.Contains("历史预警"),"Wrong market event or leaked custom title");
                ui.AiWindow.Close();
                field.Text="量突破";
                Check(view.Results.Length==4 && save.IsEnabled,"Event rule filter");
                field.Text="示例银行";
                Check(view.Results.Length==4,"Event name filter");
                field.Text="SZ000001";
                Check(view.Results.Length==4,"Event code filter");
                PressMarket(main,"EventWatch");
                Check(view.Results.Length==4,"Watched event");
                field.Text="云岚";
                Check(!save.IsEnabled && view.Results.Length==0,"Unexpected unwatched event");
                field.Clear();
                Check(view.Results.Length==7,"Watchlist and selected date");
                view.PickDay("");
                Check(view.Results.Length>25,"Clearing date");
                field.Text="示例银行";
                var csv=Radar.EventCsv(view.Results);
                Check(csv.Contains("SZ000001") && !csv.Contains("云岚") && csv.Split('\n').Length==view.Results.Length+2,
                    "Export snapshot must include filtered results across pages");
                samples=samples.ToArray();
                samples[0]=new MarketEvent { Name=" \t=1+2", Rule="x,\"y\"", Detail="\r\n@item", Source="-23", Code="sz000001" };
                var unsafeSample=Radar.EventCsv(samples.Take(1));
                Check(unsafeSample.Contains("\"'  =1+2\"") && unsafeSample.Contains("\"x,\"\"y\"\"\"") &&
                    unsafeSample.Contains("\"'  @item\"") && unsafeSample.Contains("\"'-23\""),"Unsafe CSV text");
                view.Refresh(samples);
                Check(Visuals<TextBox>(view).Single(t=>t.Name=="EventSearch")==field &&
                    field.Text=="示例银行" && view.Results.Length==62,"Event search lost on snapshot refresh");
                Console.WriteLine("Event history paging, search, date, watchlist, stable refresh and CSV tests passed.");
            }
            finally
            {
                main.Width=width; main.Height=height;
                banner.Visibility=oldBanner;
                ui.Navigate(1,true);
            }
        }
    }
}
