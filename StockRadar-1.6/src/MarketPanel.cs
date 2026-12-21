using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;

namespace StockRadar
{
    internal partial class Radar
    {
        static void AtRow(Grid grid,int row,UIElement child)
        {
            Grid.SetRow(child,row); grid.Children.Add(child);
        }
        static Grid Sections(params int[] heights)
        {
            var result=new Grid();
            foreach(int h in heights) result.RowDefinitions.Add(new RowDefinition {
                Height=h>0?new GridLength(h):new GridLength(1,GridUnitType.Star) });
            return result;
        }
        static void Right(DockPanel panel,UIElement child)
        {
            DockPanel.SetDock(child,Dock.Right); panel.Children.Add(child);
        }
        static T Spaced<T>(T item,double left=0,double right=0) where T:FrameworkElement
        {
            item.Margin=new Thickness(left,0,right,0); return item;
        }
        Border Card(UIElement content)
        {
            return new Border { Style=(Style)Window.FindResource("Card"), Child=content };
        }
        Button Chip(string title,bool active,Action call)
        {
            var btn=ActionButton(title,call);
            btn.FontSize=13; btn.Height=32; btn.Padding=new Thickness(10,2,10,2);
            btn.Foreground=B(active?Blue:Muted);
            btn.FontWeight=active ? FontWeights.DemiBold : FontWeights.Normal;
            btn.Background=active?B(Pale):Brushes.Transparent;
            return btn;
        }
        Button Pick(string[] choices,int picked,Action<int> apply)
        {
            var button=ActionButton(WithIcon(null,choices[picked],Muted,true),()=>{},"Light");
            button.Click+=delegate { Menu(button,choices,picked,apply); };
            return button;
        }
        void BuildMarketPanel()
        {
            var parent=Find<Grid>("MarketPanel");
            marketTable=Sections(65,75,0);
            parent.Children.Add(marketTable);
            var header=new DockPanel { VerticalAlignment=VerticalAlignment.Center };
            scanRefresh=ActionButton(WithIcon("M21,4 V10 H15 M20,9 A8.5,8.5 0 1 0 20,16","刷新","White"),RefreshScan,"Primary");
            Right(header,scanRefresh);
            scanPause=ActionButton("暂停监控",Toggle,"Light");
            Right(header,Spaced(scanPause,10,10));
            var alerts=ActionButton(WithIcon(BellIcon,"弹窗设置",Blue),OpenScanRules,"Light");
            alerts.ToolTip="选择哪些全市场策略弹出桌面提醒";
            alerts.Foreground=B(Blue);
            Right(header,Spaced(alerts,10));
            var picker=new Grid();
            var hint=Txt("搜索股票名称 / 代码",13,"#8796AB");
            hint.IsHitTestVisible=false;
            picker.Children.Add(hint);
            marketSearch=new TextBox { FontSize=13, MaxLength=28, Width=160 };
            picker.Children.Add(marketSearch);
            var clear=ActionButton("×",()=>marketSearch.Clear());
            clear.Padding=new Thickness(0);
            clear.Width=20; clear.Height=25;
            marketSearch.TextChanged+=delegate {
                hint.Visibility=Visible(marketSearch.Text.Length==0);
                clear.Opacity=marketSearch.Text.Length==0 ? 0 : 1;
                if (!rebuilding) NewQuery(true);
            };
            marketSearch.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape) marketSearch.Clear();
                if (e.Key==Key.Enter) NewQuery();
            };
            clear.Opacity=0;
            Right(header,new Border { Child=H(Spaced(Icon("M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 M15,15 L21,21",Muted,16),0,5),picker,clear),
                Height=34,Padding=new Thickness(9,0,5,0),CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),
                BorderBrush=B("#D7E0ED"),Background=Brushes.White });
            marketTitle=Txt("",20,Ink,true); header.Children.Add(marketTitle);
            marketSummary=H();
            header.Children.Add(Spaced(marketSummary,12));
            AtRow(marketTable,0,header);
            marketHeader=H();
            var summary=Card(marketHeader);
            summary.Margin=new Thickness(0,0,0,12);
            AtRow(marketTable,1,summary);
            var box=Sections(52,34,0,43);
            marketActions=H();
            marketActions.Margin=new Thickness(12,0,12,0);
            var filters=new DockPanel();
            var health=ActionButton(WithIcon("M2,12 H7 L10,4 L14,20 L17,12 H22","行情状态",Blue),ShowScanHealth,"Light");
            health.Name="ScanHealth";
            health.ToolTip="查看全市场报价时间、数据覆盖和提醒状态";
            var signals=ActionButton(WithIcon("M3,4 H21 V20 H3 Z M11,11 H18 V17 H11 Z","信号小窗",Blue),ToggleSignalWindow,"Light");
            signals.Name="SignalPanel";
            signals.ToolTip="打开或关闭最近四条市场信号的置顶小窗";
            marketTools=H(health,Spaced(signals,9,14));
            Right(filters,marketTools);
            filters.Children.Add(marketActions);
            AtRow(box,0,filters);
            var heading=new Border { Background=B("#F5F8FC") };
            AtRow(box,1,heading); marketHeading=heading;
            marketBody=new StackPanel();
            marketScroll=new ScrollViewer { Content=marketBody };
            AtRow(box,2,marketScroll);
            marketHint=Txt("正在加载…",14,Muted);
            marketHint.HorizontalAlignment=HorizontalAlignment.Center;
            marketHint.TextAlignment=TextAlignment.Center;
            marketHint.IsHitTestVisible=false;
            AtRow(box,2,marketHint);
            var footer=new DockPanel {Margin=new Thickness(16,0,14,0)};
            previous=ActionButton("‹  上一页",()=>ChangePage(-1));
            next=ActionButton("下一页  ›",()=>ChangePage(1));
            pageLabel=Txt("",13,Ink);
            Right(footer,H(previous,Spaced(pageLabel,8,8),next));
            marketFoot=Txt("",12,Muted);
            marketFoot.TextTrimming=TextTrimming.CharacterEllipsis;
            footer.Children.Add(marketFoot);
            AtRow(box,3,new Border { Child=footer, BorderThickness=new Thickness(0,1,0,0),BorderBrush=B(Line) });
            AtRow(marketTable,2,Card(box));
            var offline=new StackPanel { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center };
            offline.Children.Add(Icon("M12,3 A9,9 0 1 0 21,12 M12,7 A5,5 0 1 0 17,12 M12,12 L21,3",Blue,42));
            var off=Txt("模拟模式下，全市场扫描已停止",17,Ink,true);
            off.Margin=new Thickness(0,14,0,6); off.HorizontalAlignment=HorizontalAlignment.Center;
            offline.Children.Add(off);
            offline.Children.Add(Txt("切换到真实行情后，可查看沪深北股票、热门榜单和资金数据。",14,Muted));
            var enable=ActionButton("切换到真实行情",()=>SwitchFeed(true),"Primary");
            enable.HorizontalAlignment=HorizontalAlignment.Center; enable.Margin=new Thickness(0,20,0,0);
            offline.Children.Add(enable);
            marketBlank=Card(offline); marketBlank.Margin=new Thickness(0,18,0,0);
            parent.Children.Add(marketBlank);
        }
        Border marketHeading;
        StackPanel marketTools;
        void BuildMarketFilters()
        {
            marketSummary.Children.Clear();
            marketSummary.Children.Add(Pick(boardNames,boardFilter, i=>{ boardFilter=i; BuildMarketFilters(); NewQuery(); }));
            marketActions.Children.Clear();
            marketTools.Visibility=Visible(!Ranking);
            if (Ranking)
            {
                for(int k=0;k<rankNames.Length;k++)
                {
                    int id=k;
                    marketActions.Children.Add(Chip(rankNames[k],k==category,()=>{category=id; BuildMarketFilters(); NewQuery();}));
                }
                if (category==2)
                {
                    string[] floors={"不限金额","1 千万以上","5 千万以上","1 亿以上","3 亿以上"};
                    string[] values={"","1000","5000","10000","30000"};
                    marketActions.Children.Add(Spaced(Pick(floors,Array.IndexOf(values,flowLimit),i=>{
                        flowLimit=values[i]; BuildMarketFilters();NewQuery();
                    }),8));
                }
            }
            else
            {
                for (int k=0;k<readiness.Length;k++)
                {
                    int id=k;
                    var tag=Chip(k==4?"导入自选 "+prefs.Library.Count.ToString("N0"):readiness[k],k==marketFilter,()=>{marketFilter=id; BuildMarketFilters(); NewQuery();});
                    if(k==4)tag.Name="FilterImported";
                    marketActions.Children.Add(tag);
                }
                if(marketFilter==4){
                    var manage=ActionButton("管理名单",OpenLibrary);
                    manage.Foreground=B(Blue);
                    marketActions.Children.Add(Spaced(manage,10));
                }
            }
            marketHeading.Child=GridRow(null);
        }
        static Grid TableColumns()
        {
            var grid=new Grid{Margin=new Thickness(12,0,19,0)};
            foreach(double w in new double[]{1.65,1,1,1,1.12,1.26,1.02,1.12,.95})
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w,GridUnitType.Star)});
            return grid;
        }
        Grid GridRow(MarketRow row)
        {
            var g=TableColumns();
            if (row==null)
            {
                var headers=new[] { "股票","板块","最新价","涨跌幅", Ranking ? "成交额" : "MA20",
                    Ranking ? "主力净流入" : "偏离 MA20",Ranking && category>=3?"信号":"报价时间",Ranking?"资金时间":"状态","自选" };
                string[] sorting={"code","","price","change","ma","gap","","",""};
                for(int i=0;i<headers.Length;i++)
                {
                    var key=sorting[i];
                    if (!Ranking && key!="")
                    {
                        var b=ActionButton(headers[i]+(key==marketOrder ? ascend?" ↑":" ↓":" ↕"),delegate{
                            ascend=marketOrder==key?!ascend:key=="code"; marketOrder=key;
                            marketHeading.Child=GridRow(null); NewQuery();
                        });
                        b.Foreground=B(marketOrder==key ? Blue : Muted); b.FontSize=13;
                        b.HorizontalContentAlignment=i==0?HorizontalAlignment.Left:HorizontalAlignment.Right;
                        b.Padding=new Thickness(6,0,6,0); Cell(g,i,b);
                    }
                    else Cell(g,i,TableText(headers[i],i,Muted,13,false));
                }
                return g;
            }
            var info=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,4,0) };
            var name=Txt(row.Name,14,Ink,true); name.TextTrimming=TextTrimming.CharacterEllipsis;
            info.Children.Add(name); info.Children.Add(Txt(row.Code.ToUpperInvariant(),11.5,Muted));
            Cell(g,0,info);
            bool quoted=row.Price>0;
            Cell(g,1,TableText(row.Board,1,Muted));
            Cell(g,2,TableText(quoted?Number(row.Price):"—",2,quoted?Sign(row.Change):Muted,15,true));
            Cell(g,3,TableText(quoted?Pct(row.Change):"—",3,quoted?Sign(row.Change):Muted,15,true));
            if (!Ranking)
            {
                Cell(g,4,TableText(row.MA>0?Number(row.MA):"—",4));
                Cell(g,5,TableText(row.MA>0?Pct(row.Gap):"—",5,row.MA>0?Sign(row.Gap):Muted));
                Cell(g,6,TableText(TimePart(row.At),6,Muted));
                string status=row.Status=="已就绪" && row.MA<=0 ? "部分就绪" : row.Status;
                Cell(g,7,TableText(status,7,status=="监测中"?Green:Muted));
            }
            else
            {
                Cell(g,4,TableText(row.Amount>0?Amount(row.Amount):"—",4));
                Cell(g,5,TableText(row.Net.HasValue?Amount(row.Net.Value):"—",5,row.Net.HasValue?Sign(row.Net.Value):Muted));
                Cell(g,6,TableText(category<3?TimePart(row.At):rankNames[category],6,category<3?Muted:Blue,12));
                Cell(g,7,TableText(TimePart(row.FlowAt),7,Muted,12));
            }
            var watched=Stocks.FirstOrDefault(s=>s.Symbol==row.Code && s.Watched);
            var fav=ActionButton(null,delegate {
                if(watched==null) Track(row,false);
                else { watched.Watched=false; Save(); Say(row.Name+" 已移出自选，保留在股票列表"); RenderMarket(); }
            });
            fav.Height=32; fav.Width=36; fav.Padding=new Thickness(0);
            StarButton(fav,watched!=null);
            Cell(g,8,fav);
            g.Background=Brushes.Transparent;
            g.Cursor=Cursors.Hand;
            g.ToolTip=row.Name+"  ·  "+(row.Via??"")+"  "+row.At+"\n"+(row.Detail??"")+
                (!Ranking && row.MA<=0?"MA20 数据暂不完整，部分策略仍可独立计算。\n":"")+
                (row.KD==null?"":row.KD.Detail)+(row.Spike==null?"":row.Spike.Detail)+"点击查看 K 线";
            g.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                if (!e.Handled && !fav.IsMouseOver) ShowCandles(row);
            };
            return g;
        }
        static TextBlock TableText(string text,int col,string color=Ink,double size=13,bool bold=false)
        {
            var t=Txt(text??"—",size,color,bold);
            t.TextTrimming=TextTrimming.CharacterEllipsis;
            t.Margin=new Thickness(6,0,6,0);
            t.TextAlignment=col==0?TextAlignment.Left:(col>=2 && col<=5 ? TextAlignment.Right : TextAlignment.Center);
            return t;
        }
        void Metric(string name,string value,string color=Ink)
        {
            if (marketHeader.Children.Count>0)
                marketHeader.Children.Add(new Border { Height=24,Width=1,Background=B("#DEE6F2") });
            var v=Txt(value,16,color,true);
            marketHeader.Children.Add(Spaced(H(Spaced(Txt(name,13,Muted),0,10),v),17,17));
        }
        void RenderMarket()
        {
            if (!InMarket || !Real) return;
            var r=report; var p=r==null?null:r.Pulse;
            marketHeader.Children.Clear();
            scanPause.Content=paused?"继续监控":"暂停监控";
            if (Ranking)
            {
                Metric("上涨",p==null?"—":p.Rising.ToString("N0"),Sign(1));
                Metric("下跌",p==null?"—":p.Falling.ToString("N0"),Sign(-1));
                Metric("成交股票",p==null?"—":p.Quotes.ToString("N0"));
                Metric("资金覆盖",p==null?"—":p.Flows.ToString("N0"),Blue);
                Metric("行情日",p==null || string.IsNullOrEmpty(p.Date)?"—":p.Date);
            }
            else
            {
                Metric("股票总数",(r==null ? roster.Count:r.Total).ToString("N0"));
                Metric("收到报价",r==null?"—":r.Received.ToString("N0"),Blue);
                Metric("已备日线",r==null?"—":r.Cached.ToString("N0"));
                Metric("可计算",r==null?"—":r.Ready.ToString("N0"),Green);
                ((FrameworkElement)marketHeader.Children[marketHeader.Children.Count-1]).ToolTip="至少一项扫描策略已有足够的数据，MA20 还需日线数据。";
                Metric("今日信号",r==null?"—":r.DayEvents.ToString("N0"));
                if (prefs.View.Advanced && r!=null && r.Elapsed>0) Metric("上轮用时",(r.Elapsed/1000.0).ToString("0.0")+" 秒",Blue);
            }
            MarketRow[] rows=null;
            int total=0;
            if (r==null && !Ranking && marketFilter==0)
            {
                var word=marketSearch.Text.Trim();
                var pool=roster.Where(s=>(boardFilter==0 || s.Board==boardNames[boardFilter]) &&
                    (s.Code+s.Name).IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0).ToList();
                total=pool.Count;
                rows=pool.Skip((marketPage-1)*30).Take(30).ToArray();
            }
            else if (Ranking && p!=null)
            {
                total=p.Total; marketPage=Math.Max(1,p.Page); rows=p.Rows;
            }
            else if (!Ranking && r!=null)
            {
                total=r.Count; marketPage=Math.Max(1,r.Page); rows=r.Rows;
            }
            int pagesCount=Math.Max(1,(total+29)/30);
            pageLabel.Text=marketPage+" / "+pagesCount;
            previous.IsEnabled=marketPage>1; next.IsEnabled=marketPage<pagesCount;
            marketBody.Children.Clear();
            foreach(var row in rows??new MarketRow[0])
            {
                var line=new Border { Height=48,Child=GridRow(row),BorderBrush=B(Line),BorderThickness=new Thickness(0,0,0,1) };
                line.MouseEnter+=delegate { line.Background=B("#F4F8FF"); };
                line.MouseLeave+=delegate { line.Background=Brushes.Transparent; };
                marketBody.Children.Add(line);
            }
            string msg=scanBroken?"扫描服务异常，请点击刷新重试":r==null?"正在启动扫描…":
                r.Scanning && r.Received==0?"正在接收市场行情…":r.Received==0?"暂未收到有效报价，可点击刷新重试":
                !Ranking && marketFilter==4 && prefs.Library.Count==0 ? "还没有导入自选，点击上方「管理名单」添加":
                Ranking && category==2 && p!=null && p.Flows==0 ? "资金数据暂时不足，请稍后再试":
                Ranking && category>=3 && r.Cached<r.Total?"暂无匹配股票，日线数据正在补充":"当前筛选没有匹配的股票";
            marketHint.Text=msg;
            marketHint.Visibility=Visible(marketBody.Children.Count==0);
            string info=scanBroken?"扫描连接异常 · 点击刷新重试":r==null?"内置股票名单，等待扫描":paused?"监控已暂停":
                (r.Failures>0?"获取异常，保留旧快照 · ":"")+r.Session+"  ·  "+(r.Source??"")+"  "+DatePart(r.Latest)+
                (r.Scanning?"  ·  已扫描 "+r.Done.ToString("N0")+" 只":"  ·  "+(r.History??""));
            marketFoot.Text="共 "+total.ToString("N0")+" 只   ·   "+info;
            marketFoot.ToolTip=scanError ?? marketFoot.Text;
        }
    }
}
