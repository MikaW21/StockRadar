using System;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        static string SourceSummary(MarketConfig config)
        {
            string feed=config.Source=="自动"?"自动优选":config.Source+
                (string.IsNullOrEmpty(config.Backup)?"":" / "+config.Backup);
            return feed+"   ·   "+(!config.Fast?"加速关闭":"加速 "+(config.FastSeconds==3?3:5)+" 秒");
        }
        void SourceOptions(MarketConfig draft)
        {
            var caption=Txt(SourceSummary(draft),13,Muted);
            var open=ActionButton("行情源与测速",()=>OpenSourceSettings(draft,caption),"Light");
            open.Name="SourceSettings";
            Option("免费行情源","设置全市场报价、资金、K 线来源和重点加速间隔。",H(Spaced(caption,0,15),open));
        }
        Button SourceChoice(string[] labels,int selected,Action<int> changed)
        {
            var pick=ActionButton(null,()=>{},"Light");
            Action paint=()=>pick.Content=WithIcon(null,labels[selected],Muted,true);
            pick.Click+=delegate {
                Menu(pick,labels,selected,i=>{selected=i; changed(i); paint();});
            };
            paint();
            return pick;
        }
        void OpenSourceSettings(MarketConfig draft,TextBlock caption)
        {
            var pane=Sections(48,0,50);
            var header=new DockPanel();
            Right(header,CloseKey());
            header.Children.Add(Txt("行情源与测速",19,Ink,true));
            AtRow(pane,0,header);
            var box=new StackPanel();
            AtRow(pane,1,new ScrollViewer {Content=box});
            Action<string,FrameworkElement> line=(title,control)=>{
                var row=new DockPanel { MinHeight=46, Margin=new Thickness(2,0,12,0) };
                Right(row,control);
                row.Children.Add(Txt(title,14,Ink,true));
                box.Children.Add(row);
            };
            Action<string> note=message=>{
                var detail=Txt(message,12,Muted);
                detail.TextWrapping=TextWrapping.Wrap;
                detail.Margin=new Thickness(2,1,16,8);
                box.Children.Add(detail);
            };
            string primary=draft.Source, daily=draft.DailySource, minute=draft.MinuteSource, flow=draft.FlowMode;
            int interval=draft.Fast ? (draft.FastSeconds==3?3:5) : 0;
            bool allowBackup=primary=="自动" || !string.IsNullOrEmpty(draft.Backup);
            var fallback=SourceChoice(new[]{"互为备用","仅用主源"},allowBackup?0:1,i=>allowBackup=i==0);
            fallback.Visibility=Visible(primary!="自动");
            var sources=SourceChoice(new[]{"自动优选","腾讯优先","新浪优先"},primary=="新浪"?2:primary=="腾讯"?1:0,i=>{
                primary=new[]{"自动","腾讯","新浪"}[i];
                fallback.Visibility=Visible(i!=0);
            });
            line("全市场报价",H(sources,Spaced(fallback,8)));
            note("自动优选会比较腾讯和新浪的覆盖率、报价时间及响应耗时，缺项时用另一来源补充。");
            var card=new StackPanel {Margin=new Thickness(14,8,14,9)};
            var panel=new DockPanel();
            var probe=ActionButton("开始测速",()=>{},"Light");
            probe.Name="SourceProbe";
            probe.Foreground=B(Blue);
            Right(panel,probe);
            var status=Txt("沪深北 6 只样本  ·  并行检测",13,Ink,true);
            status.TextTrimming=TextTrimming.CharacterEllipsis;
            panel.Children.Add(status);
            card.Children.Add(panel);
            var detailBox=new StackPanel();
            Action<string> info=s=>{
                var row=Txt(s,12,Muted);
                row.TextWrapping=TextWrapping.Wrap;
                row.Margin=new Thickness(0,4,0,1);
                detailBox.Children.Add(row);
            };
            info("测速仅比较报价接口，休市时返回收盘快照。");
            card.Children.Add(detailBox);
            box.Children.Add(new Border {Child=card, Background=B("#F1F6FF"), CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,12,6)});
            probe.Click+=async delegate {
                if (scanner==null || paused) {status.Text="请先恢复真实行情监控";return;}
                int token=overlayId;
                var core=scanner;
                probe.IsEnabled=false;
                status.Text="正在检测腾讯和新浪…";
                detailBox.Children.Clear();
                var result=await core.Request("probe");
                if (closed || token!=overlayId || core!=scanner || !Real) return;
                probe.IsEnabled=true; probe.Content="重新测速";
                if (result==null || result.Probes==null) {
                    status.Text="暂时无法测速";
                    info(result==null?"未收到响应":result.Error??"请稍后重试");
                    return;
                }
                status.Text=(string.IsNullOrEmpty(result.Preferred)?"暂无可用来源":"本次优选 "+result.Preferred)+
                    "  ·  "+result.Session+"  "+TimePart(result.ProbeAt)+(result.ProbeCached?"（10 秒内缓存）":"");
                foreach (var test in result.Probes)
                {
                    string quality=test.Count==0?"无有效报价":
                        result.Live ? "有效 "+test.Fresh+" 只"+(test.Fresh==0?"":"  ·  报价滞后中位数 "+test.Age+" 秒")
                        : "最新快照 "+DatePart(test.Latest);
                    info(test.Source+"    "+test.Millis+" ms    覆盖 "+test.Count+" / "+test.Samples+"    "+quality);
                    if (!string.IsNullOrEmpty(test.Problem)) info(test.Problem);
                }
                if (!result.Live) info("休市测速仅作参考，请在盘中复测报价时效。");
            };
            var flowChoice=SourceChoice(new[]{"东财自动","东财分批优先","关闭资金"},flow=="关闭"?2:flow=="分批优先"?1:0,
                i=>flow=new[]{"自动","分批优先","关闭"}[i]);
            line("主力资金",flowChoice);
            note("自动模式先查东财分页，再分批补缺。关闭资金会影响资金榜和相关策略。");
            line("前复权日线",SourceChoice(new[]{"腾讯优先","同花顺优先"},daily=="同花顺"?1:0,i=>daily=i==0?"腾讯":"同花顺"));
            line("分钟 K 线",SourceChoice(new[]{"腾讯优先","新浪优先"},minute=="新浪"?1:0,i=>minute=i==0?"腾讯":"新浪"));
            note("K 线失败时尝试备用源。北交所日线用同花顺，分钟线用新浪，已缓存的日线保留。");
            line("重点加速",SourceChoice(new[]{"关闭","5 秒","3 秒"},interval==0?0:interval==5?1:2,i=>interval=new[]{0,5,3}[i]));
            note("优先自选、等待确认、最近查看、指定代码和接近阈值的股票，最多 200 只。间隔是请求目标，异常时会退避重试。");
            var foot=new DockPanel();
            var apply=ActionButton("应用到草稿",()=>{
                draft.Source=primary;
                draft.Backup=primary=="自动" || !allowBackup ? "" : primary=="腾讯"?"新浪":"腾讯";
                draft.DailySource=daily??"";
                draft.MinuteSource=minute??"";
                draft.FlowMode=flow??"";
                draft.Fast=interval!=0;
                draft.FastSeconds=interval;
                caption.Text=SourceSummary(draft);
                CloseOverlay();
                Say("已更新草稿，请点击「保存扫描设置」");
            },"Primary");
            apply.Name="SourceApply";
            Right(foot,apply);
            foot.Children.Add(Txt("返回策略页后点击「保存扫描设置」生效。",13,Muted));
            AtRow(pane,2,foot);
            OpenOverlay(pane,640,620);
        }
    }
}
