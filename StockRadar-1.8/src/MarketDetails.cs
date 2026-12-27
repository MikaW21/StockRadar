using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Web.Script.Serialization;

namespace StockRadar
{
    internal partial class Radar
    {
        int overlayId;
        bool loadingEvents;
        internal MarketEvent[] marketEvents = new MarketEvent[0];
        internal CandlePlot candlePlot;
        internal MarketBar[] candles;
        TextBlock candleState, candleStamp;
        StackPanel candleMessage;
        StackPanel periods;
        MarketRow selectedRow;
        string chartInterval, chartSource;
        Button candleAi;
        readonly string[] frames={"day","1","5","15","30","60"};
        readonly string[] frameNames={"日 K","1 分","5 分","15 分","30 分","60 分"};
        void OpenOverlay(UIElement content, double width, double maxHeight,bool chartView=false)
        {
            var layer=Find<Grid>("Overlay");
            layer.Children.Clear();
            var card=Card(content);
            if(chartView) {card.Background=B(Night?"#121E2F":"#FFFFFF");card.BorderBrush=B(DeskLine);}
            card.Padding=new Thickness(22,16,22,16);
            card.Margin=new Thickness(20,24,20,24);
            card.MaxWidth=width;
            card.MaxHeight=maxHeight;
            layer.Children.Add(card);
            layer.Visibility=Visibility.Visible;
            layer.Focusable=true; layer.Focus();
        }
        internal void CloseOverlay()
        {
            overlayId++;
            var layer=Find<Grid>("Overlay");
            layer.Children.Clear(); layer.Visibility=Visibility.Collapsed;
            candlePlot=null; candles=null; selectedRow=null;
            chartInterval=chartSource=null; candleAi=null;
            candleMessage=null; candleStamp=null; candleState=null; periods=null;
        }
        Button CloseKey()
        {
            var key=ActionButton(Icon(Cross,Muted,20),CloseOverlay);
            key.Padding=new Thickness(4); key.ToolTip="关闭（Esc）"; return key;
        }
        internal void ShowCandles(MarketRow row){ShowCandles(row,0);}
        void ShowCandles(MarketRow row,int initialPeriod)
        {
            if (!Real || row==null || scanner==null) return;
            selectedRow=row;
            var box=Sections(43,50,0,40);
            var head=new DockPanel { VerticalAlignment=VerticalAlignment.Center };
            var close=CloseKey();close.Content=Icon(Cross,DeskMuted,20);close.ToolTip="关闭图表（Esc）";
            Right(head,close);
            var watched=Stocks.Any(s=>s.Symbol==row.Code && s.Watched);
            Right(head,Spaced(ActionButton(watched?"查看自选":"＋ 加自选并查看",()=>Track(row,true),"Primary"),10,12));
            var copy=ActionButton(Icon(CopyIcon,DeskMuted),()=>CopyCode(new Stock{Code=row.Code.Substring(2)}),"Light");
            MarketButton(copy);
            copy.ToolTip="复制股票代码";
            Right(head,copy);
            var official=OfficialButton(()=>row.Code,"CandleOfficial");
            MarketButton(official);
            Right(head,Spaced(official,0,8));
            var ai=candleAi=ActionButton("AI 解读",()=>OpenAiChart(row),"Light");
            MarketButton(ai);ai.Name="CandleAi"; ai.Foreground=B(DeskBlue);
            Right(head,Spaced(ai,0,8));
            head.Children.Add(H(Txt(row.Name,19,DeskInk,true),Spaced(Txt(row.Code.ToUpperInvariant(),13,DeskMuted),10,18),
                Txt(row.Price>0?Number(row.Price)+"  "+Pct(row.Change):"",18,DeskTone(row.Change),true)));
            AtRow(box,0,head);
            periods=H(); AtRow(box,1,periods);
            candlePlot=new CandlePlot{Night=Night,NightUp=B(DeskTone(1)),NightDown=B(DeskTone(-1))};
            candleMessage=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var chartArea=new Grid();
            chartArea.Children.Add(candlePlot);
            chartArea.Children.Add(candleMessage);
            AtRow(box,2,chartArea);
            candleState=Txt("",13,DeskMuted); candleState.TextTrimming=TextTrimming.CharacterEllipsis;
            var foot=new DockPanel();
            Right(foot,Spaced(Txt("← → 逐根看  ·  滚轮缩放  ·  拖动平移",12,DeskMuted),12)); foot.Children.Add(candleState);
            AtRow(box,3,foot);
            OpenOverlay(box,Math.Max(930,Window.ActualWidth/appliedScale*.84),Math.Max(590,Window.ActualHeight/appliedScale*.86),true);
            // Expanding the visible plot is a change of view, not a refresh.
            // No background cache is substituted on other entry points.
            bool same=page==0 && !deskCompare && !paused && shownSymbol==row.Code &&
                current.Symbol==row.Code && deskPeriod==initialPeriod && shownPeriod==initialPeriod &&
                inlineSeries!=null && Find<Grid>("DeskBars").IsVisible;
            LoadCandles(initialPeriod,same?inlineSeries:null);
        }
        internal async void LoadCandles(int period,MarketReport visible=null)
        {
            if (selectedRow==null || scanner==null || period<0 || period>=frames.Length) return;
            int id=++overlayId;
            periods.Children.Clear();
            for (int k=0;k<frames.Length;k++)
            {
                int p=k;
                var chip=MarketChip(frameNames[p],period==p,()=>LoadCandles(p));
                if(p==period)chip.ToolTip="重新获取 "+frameNames[p];
                periods.Children.Add(chip);
            }
            string detail=(selectedRow.Detail??"")+(selectedRow.KD==null?"":selectedRow.KD.Detail)+(selectedRow.Spike==null?"":selectedRow.Spike.Detail);
            string basis=period==0?"前复权":"不复权";
            var quote=candleStamp=Txt(basis+(string.IsNullOrWhiteSpace(selectedRow.At)?"":"  ·  报价 "+DatePart(selectedRow.At)),12,DeskMuted);
            quote.ToolTip=detail;
            periods.Children.Add(Spaced(quote,16));
            candleState.Text=paused?"监控已暂停，请继续监控后重试":"正在获取 "+frameNames[period]+" 行情…";
            candleState.Foreground=B(DeskMuted);
            candleState.ToolTip=null;
            candles=null; chartInterval=chartSource=null;
            candlePlot.Visibility=Visibility.Hidden;
            candleAi.IsEnabled=paused;
            candleAi.ToolTip=paused?"监控暂停，仅使用已有快照":"正在加载 K 线";
            if (visible!=null)
            {
                candleAi.IsEnabled=true;
                PresentChart(period,visible,false);
                candlePlot.CopyRange(inlinePlot);
                return;
            }
            ChartMessage(period,id,paused);
            if (paused) return;
            foreach(Button btn in periods.Children.OfType<Button>()) btn.IsEnabled=false;
            var host=scanner;
            MarketReport response;
            try
            {
                response=ChartReader==null ? await host.Request("candles","code="+selectedRow.Code+"&period="+frames[period])
                    : await ChartReader(selectedRow.Code,frames[period]);
            }
            catch (Exception) { response=null; }
            if (closed || id!=overlayId || !Real || host!=scanner) return;
            candleAi.IsEnabled=true;
            candleAi.ToolTip="无可用 K 线，仅使用已有快照";
            foreach(Button btn in periods.Children.OfType<Button>()) btn.IsEnabled=true;
            if (response==null || response.Bars==null || response.Bars.Length==0)
            {
                candleState.Text=response==null?"K 线获取失败，请重试":response.Error??"暂无 K 线，点击周期重试";
                candleState.ToolTip=candleState.Text;
                ChartMessage(period,id,true);
                return;
            }
            RememberChart(selectedRow.Code,period,response);
            PresentChart(period,response,false);
        }

        void PresentChart(int period,MarketReport response,bool fromCache)
        {
            string detail=(selectedRow.Detail??"")+(selectedRow.KD==null?"":selectedRow.KD.Detail)+(selectedRow.Spike==null?"":selectedRow.Spike.Detail);
            candleMessage.Children.Clear();
            candleMessage.Visibility=Visibility.Collapsed;
            candles=response.Bars;
            chartInterval=frameNames[period];
            chartSource=(fromCache?"历史缓存 · ":"")+response.Source;
            if (fromCache)
            {
                candleStamp.Text="历史缓存  ·  截至 "+candles.Last().Time;
                candleStamp.Foreground=B(Night?"#FFBD5F":"#99520D");
                candleStamp.ToolTip="行情源未能更新，图表与顶部报价的时间可能不同。点击周期可重试。";
                candleState.Foreground=B(Night?"#FFBD5F":"#99520D");
                detail="点击当前周期重新获取";
            }
            candleAi.ToolTip="使用 "+chartInterval+" 最近 8 根价格与成交量，不上传截图";
            if (assistant!=null) assistant.ChartReady(selectedRow.Code);
            candlePlot.Set(candles);
            candlePlot.Visibility=Visibility.Visible;
            candleState.Text=chartSource+"  ·  "+candles.Length+" 根  ·  截至 "+candles.Last().Time+
                (string.IsNullOrWhiteSpace(detail)?"":"  ·  "+detail);
            candleState.ToolTip=candleState.Text;
        }
        void PageSelector(string label,Action toggle)
        {
            var button=ActionButton(WithIcon("M4,8 H20 L16,4 M20,16 H4 L8,20",label,Blue),toggle,"Light");
            button.Foreground=B(Blue);
            Stack("PageActions").Children.Insert(0,Spaced(button,0,10));
        }
        void ShowEventPage()
        {
            if (Real) PageSelector(showMarketEvents?"查看重点预警":"查看市场信号",()=>{
                showMarketEvents=!showMarketEvents; Navigate(2);
            });
            if (!showMarketEvents || !Real) { ShowHistory(); return; }
            var view=new EventHistory(this);
            Stack("Body").Children.Add(view);
            view.Refresh(marketEvents);
            LoadMarketEvents();
        }
        async void LoadMarketEvents()
        {
            if (scanner==null || loadingEvents || !showMarketEvents || page!=2) return;
            int id=revision;
            loadingEvents=true;
            var result=await scanner.Request("events");
            if (closed || id!=revision) return;
            loadingEvents=false;
            if(result.Error!=null) { Say(result.Error); return; }
            marketEvents=result.Events??new MarketEvent[0];
            if (page==2 && showMarketEvents) RenderMarketEvents();
        }
        void RenderMarketEvents()
        {
            var view=Stack("Body").Children.OfType<EventHistory>().FirstOrDefault();
            if (view!=null) view.Refresh(marketEvents);
        }
        static T Clone<T>(T original)
        {
            var serializer=new JavaScriptSerializer();
            return serializer.Deserialize<T>(serializer.Serialize(original));
        }
        void OpenScanRules()
        {
            if (Real) Navigate(1,true);
        }
        MarketConfig scanDraft;
        void RedrawDraft()
        {
            var scroll=Find<ScrollViewer>("BodyScroll");
            double y=scroll.VerticalOffset;
            Navigate(1,true);
            scroll.ScrollToVerticalOffset(y);
        }
        void ShowRulePage()
        {
            if (Real) PageSelector(editMarket?"查看重点策略":"全市场策略与弹窗",()=>{
                editMarket=!editMarket; Navigate(1);
            });
            if (!Real || !editMarket) { ShowRules(); return; }
            Label("PageDesc").Text="全市场  ·  保存后生效";
            if (report==null || report.Config==null)
            {
                Note("扫描数据尚未就绪，请稍后再试。"); return;
            }
            var config=scanDraft ?? (scanDraft=Clone(report.Config));
            bool advanced=prefs.View.Advanced;
            if (advanced)
            {
                var add=ActionButton("＋ 组合策略",()=> {
                    if(config.Rules.Length>=24) {Say("最多保存 24 条策略");return;}
                    EditCombination(config,null,RedrawDraft);
                },"Light");
                add.Name="NewCombination";
                Stack("PageActions").Children.Add(Spaced(add,0,10));
            }
            var preview=ActionButton(WithIcon(BellIcon,"预览弹窗",Blue),()=>PreviewMarketPopup(config),"Light");
            preview.Name="MarketPreview";
            preview.ToolTip="用示例股票预览，不触发真实预警或写入记录";
            preview.Foreground=B(Blue);
            Stack("PageActions").Children.Add(Spaced(preview,0,10));
            var save=ActionButton("保存扫描设置",()=>{},"Primary");
            save.Name="MarketSave";
            save.Click+=delegate { CommitScanSettings(config,save); };
            Stack("PageActions").Children.Add(save);
            var count=Txt("",14,Blue,true);
            var master=ActionButton("开启桌面弹窗",()=>{},"Light");
            Action updateCount=delegate {
                int n=config.Rules.Count(x=>x.Enabled && x.Popup);
                count.Text=!prefs.Popup?"总开关已关闭":n==0?"尚未选中策略":"已选 "+n+" 项策略";
                count.Foreground=B(!prefs.Popup?"#A25A09":n==0?Muted:Blue);
                master.Visibility=Visible(!prefs.Popup);
            };
            master.Click+=delegate { SetDesktopPopup(true); Save(); updateCount(); };
            updateCount();
            Option("全市场弹窗",advanced?"可逐条设置条件、范围、通知和监控时段。":"打开「扫描」和「弹窗」并保存。高级模式可编辑组合条件和通知。",H(count,Spaced(master,12)));
            if (advanced)
            {
                SourceOptions(config);
                int[] seconds={15,30,60};
                var freq=Choices(seconds.Select(n=>n+" 秒").ToArray(),()=>Math.Max(0,Array.IndexOf(seconds,config.Period)),i=>config.Period=seconds[i]);
                Option("扫描间隔","目标间隔受网络及行情源限制。重点加速可在行情源设置中调整。",
                    H(Spaced(freq,0,14),StrategyFiles(config)));
            }
            for(int i=0;i<config.Rules.Length;i++)
            {
                var rule=config.Rules[i];
                int j=Array.FindIndex(report.Config.Rules,r=>r.ID==rule.ID);
                int coverage=j>=0 && report.Covered!=null && report.Covered.Length>j ? report.Covered[j] : 0;
                string label=StrategyTitle(rule);
                var step=ActionButton("条件",()=>{},"Light");
                step.Name="EditCondition"+i;
                step.Click+=delegate {
                    if (rule.Kind=="combo") EditCombination(config,rule,RedrawDraft);
                    else EditRule(rule,step);
                };
                var popup=Switch(label+" · 弹窗",()=>rule.Popup,v=>{rule.Popup=v;updateCount();},false);
                popup.Name="MarketPopup"+i;
                ToolTipService.SetShowOnDisabled(popup,true);
                var popupLabel=Txt("弹窗",13);
                Action sync=delegate {
                    popup.IsEnabled=rule.Enabled;
                    popupLabel.Foreground=B(rule.Enabled?Ink:Muted);
                    popup.ToolTip=rule.Enabled?"在桌面上显示这条策略的新信号":"请先打开此策略的扫描开关";
                    updateCount();
                };
                var enabled=Switch(label+" · 扫描",()=>rule.Enabled,v=>{rule.Enabled=v;sync();},false);
                enabled.Name="MarketEnabled"+i;
                sync();
                var actions=H();
                if (advanced)
                {
                    var scope=ActionButton("范围",()=>EditFilter(rule,RedrawDraft),"Light");
                    scope.Name="EditFilter"+i;
                    var notice=ActionButton("通知",()=>EditNotice(rule,RedrawDraft),"Light");
                    notice.Name="EditNotice"+i;
                    notice.ToolTip="提示音、语音、优先级及弹窗设置";
                    var more=ActionButton("•••",()=>{});
                    more.Name="RuleActions"+i;
                    more.ToolTip="复制或删除策略";
                    more.Click+=delegate { RuleActions(more,config,rule); };
                    foreach(var control in new[]{step,scope,notice,more})
                        actions.Children.Add(Spaced(control,0,6));
                }
                var summary=NoticeSummary(rule);
                string info=(rule.ImportedOnly?"导入自选 · ":"")+rule.Scope+"  ·  "+(j<0?"未保存":"覆盖 "+coverage.ToString("N0")+" 只")+"  ·  冷却 "+rule.Cool+" 分钟";
                if(!string.IsNullOrEmpty(summary)) info+="  ·  "+summary;
                Option(label,info,H(actions,Spaced(Txt("扫描",13),6,4),enabled,Spaced(popupLabel,16,4),popup));
            }
            Note("只打开「扫描」会保留记录。多只股票同时触发时合并为一个弹窗，可在「预警记录 → 查看市场信号」查看详情。日线下载进度见市场扫描页。");
        }
        static string Describe(MarketRule rule)
        {
            switch(rule.Kind)
            {
                case "up": return "股价上穿 MA"+rule.N;
                case "down":return "股价下穿 MA"+rule.N;
                case "near":return "靠近 MA"+rule.N;
                case "gold":return "均线金叉 · MA"+rule.N+" / MA"+rule.M;
                case "dead":return "均线死叉 · MA"+rule.N+" / MA"+rule.M;
                case "div":return "MACD 与 RSI 顶背离";
                case "kd":return "KD 底背离";
                case "flow":return "主力净流入 ≥ "+rule.Band.ToString("N0")+" 万元";
                case "vol":return "低位放量 ≥ "+rule.Band.ToString("0.##")+" 倍";
                case "combo":return rule.Title??"组合策略";
                default:return "KD 底背离且低位放量";
            }
        }
        void EditRule(MarketRule rule, Button opener)
        {
            var copy=Clone(rule);
            var content=new StackPanel();
            var head=new DockPanel();
            Right(head,CloseKey()); head.Children.Add(Txt(Describe(rule),17,Ink,true));
            content.Children.Add(head);
            var entries=new List<Func<bool>>();
            var error=Txt("",13,Red);
            Action<string,double,double,double,Action<double>> field=(title,start,min,max,write)=>{
                var line=new DockPanel { Height=42 };
                var edit=new TextBox { Text=start.ToString("0.##"),Width=88,TextAlignment=TextAlignment.Center };
                Right(line,new Border { Child=edit,Height=33,BorderThickness=new Thickness(1),BorderBrush=B("#CED9E9"),CornerRadius=new CornerRadius(6) });
                line.Children.Add(Txt(title)); content.Children.Add(line);
                entries.Add(()=>{
                    double n;
                    if (!double.TryParse(edit.Text,out n) || !(n>=min && n<=max) || (min>=0 && min%1==0 && n%1!=0))
                    {
                        error.Text=title+" 应为 "+min+" 至 "+max; return false;
                    }
                    write(n); return true;
                });
            };
            var range=new DockPanel{Height=48};
            Right(range,Choices(boardNames,()=>Math.Max(0,Array.IndexOf(boardNames,copy.Scope)),i=>copy.Scope=boardNames[i]));
            range.Children.Add(Txt("范围")); content.Children.Add(range);
            if(rule.Kind=="flow") field("净流入（万元）",rule.Band,1,10000000,n=>copy.Band=n);
            else if(rule.Kind=="gold"||rule.Kind=="dead")
            {
                field("快线周期（日）",rule.N,2,249,n=>copy.N=(int)n);
                field("慢线周期（日）",rule.M,3,250,n=>copy.M=(int)n);
            }
            else
            {
                bool simple=rule.Kind=="up"||rule.Kind=="down"||rule.Kind=="near";
                field(simple?"均线周期（日）":"回看天数",rule.N,simple?2:5,simple?250:120,n=>copy.N=(int)n);
                if(rule.Kind=="vol"||rule.Kind=="kdvol")
                {
                    field("均量天数",rule.M,2,60,n=>copy.M=(int)n);
                    field("放量倍数",rule.Band,1.01,100,n=>copy.Band=n);
                    field("距低点幅度（%）",rule.Zone,0,30,n=>copy.Zone=n);
                }
            }
            field("连续确认（秒）",rule.Hold,0,600,n=>copy.Hold=(int)n);
            field("冷却（分钟）",rule.Cool,0,1440,n=>copy.Cool=(int)n);
            content.Children.Add(error);
            var ok=ActionButton("保存此条件",()=>{
                if(!entries.All(test=>test())) return;
                if ((copy.Kind=="gold" || copy.Kind=="dead") && copy.N>=copy.M) {error.Text="慢线周期必须大于快线周期";return;}
                rule.Scope=copy.Scope; rule.M=copy.M;rule.N=copy.N;rule.Cool=copy.Cool;rule.Hold=copy.Hold;
                rule.Zone=copy.Zone; rule.Band=copy.Band;
                CloseOverlay(); RedrawDraft();
                Say("条件已调整，点击「保存扫描设置」生效");
            },"Primary");
            ok.Margin=new Thickness(0,10,0,0); content.Children.Add(ok);
            OpenOverlay(new ScrollViewer{Content=content,VerticalAlignment=VerticalAlignment.Center},450,Math.Min(560,content.Children.Count*44+52));
        }
        async void CommitScanSettings(MarketConfig config,Button button)
        {
            if (scanner==null || scanAction) return;
            int id=revision;
            if(new JavaScriptSerializer().Serialize(config).Length>120000) { Say("配置过大，请减少策略条数");return; }
            scanAction=true; button.IsEnabled=false;
            var result=await scanner.Request("configure",ScanQuery(),config);
            if (closed || revision!=id) return;
            scanAction=false; button.IsEnabled=true;
            if (!string.IsNullOrEmpty(result.Error)) { Say(result.Error); return; }
            report=result;
            scanDraft=null;
            ResetMarketPopups();
            if (page==1 && editMarket) Navigate(1);
            int n=result.Config.Rules.Count(x=>x.Enabled && x.Popup);
            Say(n==0?"扫描设置已保存，未开启全市场弹窗":prefs.Popup?"已保存，"+n+" 项扫描策略开启弹窗":"已保存，桌面弹窗总开关仍处于关闭状态");
        }
    }
}
