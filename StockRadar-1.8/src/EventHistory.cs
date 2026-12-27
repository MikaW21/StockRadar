using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;

namespace StockRadar
{
    internal partial class Radar
    {
        // Keep the filter controls in place when the scanner publishes a new snapshot.
        internal sealed class EventHistory : DockPanel
        {
            const int PageSize=25;
            readonly Radar ui;
            readonly StackPanel rows=new StackPanel { Name="EventRows" };
            readonly ScrollViewer scroll;
            readonly TextBox search=new TextBox { Name="EventSearch", FontSize=13, MaxLength=80, Width=175 };
            readonly Button date, previous, next, export;
            readonly TextBlock counter=Txt("",13,Muted);
            HashSet<string> watched;
            MarketEvent[] events;
            internal MarketEvent[] Results { get; private set; }
            string day="";
            bool onlyWatched,onlyImports;
            string previousLibrary;
            int page;

            internal EventHistory(Radar parent)
            {
                ui=parent;
                SetBinding(HeightProperty,new Binding("ActualHeight") { Source=ui.Find<ScrollViewer>("BodyScroll") });
                export=ui.ActionButton("导出 CSV",()=>ui.ExportEvents(Results),"Primary");
                export.Name="EventExport";
                export.ToolTip="导出所有符合筛选条件的记录，包含其他页";
                ui.Stack("PageActions").Children.Add(export);

                date=ui.ActionButton(WithIcon(null,"全部日期",Muted,true),ChooseDate,"Light");
                date.Name="EventDate";
                date.ToolTip="选择有市场信号的日期";
                var toggle=ui.Switch("只看自选股",()=>onlyWatched,on=>{ onlyWatched=on; Filter(); },false);
                toggle.Name="EventWatch";
                var imported=ui.Switch("只看导入自选",()=>onlyImports,on=>{onlyImports=on;Filter();},false);
                imported.Name="EventImports";
                previous=ui.ActionButton("上一页",()=>ShowPage(page-1),"Light");
                previous.Name="EventPrevious";
                next=ui.ActionButton("下一页",()=>ShowPage(page+1),"Light");
                next.Name="EventNext";
                var bar=new DockPanel { Height=56, Margin=new Thickness(18,0,18,0) };
                Right(bar,H(previous,Spaced(counter,12,12),next));
                bar.Children.Add(H(SearchBox(),Spaced(date,9,13),Txt("仅自选",13,Muted),Spaced(toggle,3,7),
                    Txt("仅导入",13,Muted),Spaced(imported,3)));
                DockPanel.SetDock(bar,Dock.Top);
                Children.Add(bar);
                var head=Columns(Txt("股票",13,Muted),Txt("触发价",13,Muted),Txt("策略与触发详情",13,Muted),
                    Txt("触发时间",13,Muted),Txt("操作",13,Muted));
                var labels=new Border { Background=B("#F6F8FC"), Height=35, Child=head };
                DockPanel.SetDock(labels,Dock.Top);
                Children.Add(labels);

                scroll=new ScrollViewer { Content=rows, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
                rows.SizeChanged+=delegate {head.Margin=new Thickness(18,0,18+Math.Max(0,labels.ActualWidth-rows.ActualWidth),0);};
                Children.Add(scroll);
            }

            internal void FocusSearch()
            {
                search.Focus();
                search.SelectAll();
            }
            Border SearchBox()
            {
                var hint=Txt("搜索代码 / 名称 / 策略",13,"#8796AB");
                search.ToolTip="搜索代码、股票名称或策略（Ctrl+F）";
                hint.IsHitTestVisible=false;
                var input=new Grid();
                input.Children.Add(hint);
                input.Children.Add(search);
                var clear=ui.ActionButton("×",()=>search.Clear());
                clear.Padding=new Thickness(0);
                clear.Width=21;
                clear.Height=25;
                clear.ToolTip="清空搜索";
                clear.Visibility=Visibility.Hidden;
                search.TextChanged+=delegate {
                    hint.Visibility=Visible(search.Text.Length==0);
                    clear.Visibility=search.Text.Length==0?Visibility.Hidden:Visibility.Visible;
                    Filter();
                };
                search.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.Key==Key.Escape) {search.Clear();e.Handled=true;}
                };
                return new Border {
                    Child=H(Spaced(Icon("M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 M15,15 L21,21",Muted,16),0,6),input,clear),
                    Height=34,Padding=new Thickness(9,0,5,0),CornerRadius=new CornerRadius(7),
                    BorderThickness=new Thickness(1),BorderBrush=B("#D7E0ED") };
            }
            static string DayOf(MarketEvent hit)
            {
                return hit.Time!=null && hit.Time.Length>=10 ? hit.Time.Substring(0,10) : "";
            }
            void ChooseDate()
            {
                var dates=new[]{""}.Concat(events.Select(DayOf).Concat(new[]{day}).Where(s=>s!="")
                    .Distinct().OrderByDescending(s=>s,StringComparer.Ordinal)).ToArray();
                var labels=dates.Select(d=>d==""?"全部日期":d).ToArray();
                ui.Menu(date,labels,Array.IndexOf(dates,day),i=>PickDay(dates[i]));
            }
            internal void PickDay(string value)
            {
                day=value;
                date.Content=WithIcon(null,day==""?"全部日期":day,day==""?Muted:Blue,true);
                Filter();
            }
            static bool Same(MarketEvent a,MarketEvent b)
            {
                return a.ID==b.ID && a.Code==b.Code && a.Name==b.Name && a.Time==b.Time &&
                    a.Price==b.Price && a.Rule==b.Rule && a.Detail==b.Detail && a.Source==b.Source;
            }
            internal void Refresh(MarketEvent[] latest)
            {
                var symbols=new HashSet<string>(ui.Stocks.Where(s=>s.Watched).Select(s=>s.Symbol),StringComparer.OrdinalIgnoreCase);
                if (events!=null && previousLibrary==ui.libraryId && watched.SetEquals(symbols) && events.Length==latest.Length &&
                    events.Zip(latest,Same).All(equal=>equal)) return;
                watched=symbols;
                previousLibrary=ui.libraryId;
                events=latest;
                Filter(false);
            }
            static bool Matches(string value,string query)
            {
                return (value??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
            }
            void Filter(bool reset=true)
            {
                string query=search.Text.Trim();
                Results=events.Where(e=>(!onlyWatched || watched.Contains(e.Code)) &&
                    (!onlyImports || ui.prefs.Library.Contains(e.Code)) &&
                    (day.Length==0 || DayOf(e)==day) && (query.Length==0 || Matches(e.Code,query) ||
                    Matches(e.Name,query) || Matches(e.Rule,query))).ToArray();
                ui.Label("PageDesc").Text="市场信号  ·  "+Results.Length+" / "+events.Length+" 条";
                counter.ToolTip="当前页 / 总页数，每页 25 条，最多保留最近 500 条";
                export.IsEnabled=Results.Length>0;
                export.Content=Results.Length==0?"导出 CSV":"导出 "+Results.Length+" 条 CSV";
                ShowPage(reset?0:page,reset);
            }
            void ShowPage(int requested,bool top=true)
            {
                int count=Math.Max(1,(Results.Length+PageSize-1)/PageSize);
                page=Math.Max(0,Math.Min(requested,count-1));
                previous.IsEnabled=page>0;
                next.IsEnabled=page<count-1;
                counter.Text=(page+1)+" / "+count;
                rows.Children.Clear();
                if(top) scroll.ScrollToTop();
                if(Results.Length==0)
                {
                    var tip=Txt(events.Length==0?"暂无市场信号。交易时段触发的全市场预警会显示在这里。":"没有匹配的信号，请调整日期、自选或搜索条件。",14,Muted);
                    tip.HorizontalAlignment=HorizontalAlignment.Center;
                    tip.Margin=new Thickness(0,56,0,0);
                    rows.Children.Add(tip);
                }
                foreach(var e in Results.Skip(page*PageSize).Take(PageSize))
                    rows.Children.Add(EventRow(e));
            }

            static Grid Columns(params FrameworkElement[] cells)
            {
                var grid=new Grid { Margin=new Thickness(18,0,18,0) };
                double[] widths={139,80,0,135,162};
                for (int i=0;i<widths.Length;i++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition {
                        Width=widths[i]==0?new GridLength(1,GridUnitType.Star):new GridLength(widths[i]) });
                    Grid.SetColumn(cells[i],i);
                    grid.Children.Add(cells[i]);
                }
                cells[4].HorizontalAlignment=HorizontalAlignment.Center;
                return grid;
            }
            static StackPanel Pair(string title,string subtitle)
            {
                var primary=Txt(title,14,Ink,true);
                var secondary=Txt(subtitle,12,Muted);
                primary.TextTrimming=secondary.TextTrimming=TextTrimming.CharacterEllipsis;
                secondary.Margin=new Thickness(0,2,0,0);
                var pair=new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,12,0) };
                pair.Children.Add(primary);
                pair.Children.Add(secondary);
                return pair;
            }
            UIElement EventRow(MarketEvent e)
            {
                var row=new MarketRow { Name=e.Name, Code=e.Code, At=e.Time, Detail=e.Rule+"  "+e.Detail };
                var details=Pair(e.Rule,string.IsNullOrWhiteSpace(e.Detail)?e.Source:e.Detail);
                var open=ui.ActionButton(details,()=>ui.ShowCandles(row));
                open.Padding=new Thickness(0,5,0,5);
                open.ToolTip=row.Detail+"\n点击看 K 线";
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var add=ui.ActionButton(watched.Contains(e.Code)?"查看自选":"加入自选",()=>ui.Track(row,true),"Light");
                var when=Txt(DatePart(e.Time),13,Muted);
                when.ToolTip=e.Time;
                var actions=H(ui.AlertAiButton(e),Spaced(add,7));
                var grid=Columns(Pair(e.Name,(e.Code??"").ToUpperInvariant()),Txt(Number(e.Price),15,Ink,true),open,when,actions);
                return new Border { Height=59, Child=grid, BorderBrush=B(Line), BorderThickness=new Thickness(0,0,0,1) };
            }
        }

        static string CsvCell(string value)
        {
            // Quote data and neutralize spreadsheet formulas, including leading tabs and carriage returns.
            var text=(value??"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' ').Replace("\0","");
            var first=text.TrimStart();
            if(first.Length>0 && "=+-@＝＋－＠".IndexOf(first[0])>=0) text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        internal static string EventCsv(IEnumerable<MarketEvent> events)
        {
            var csv=new StringBuilder("触发时间,股票代码,股票名称,触发价,预警策略,触发详情,行情来源\r\n");
            foreach(var e in events)
            {
                // Keep the exchange prefix so Excel preserves leading zeroes in SZ000001.
                var fields=new[] {e.Time,(e.Code??"").ToUpperInvariant(),e.Name,e.Price.ToString("F2",CultureInfo.InvariantCulture),
                    e.Rule,e.Detail,e.Source};
                csv.Append(string.Join(",",fields.Select(CsvCell))).Append("\r\n");
            }
            return csv.ToString();
        }
        void ExportEvents(MarketEvent[] snapshot)
        {
            if(snapshot==null || snapshot.Length==0) return;
            try
            {
                var save=new SaveFileDialog { FileName="StockRadar-市场信号-"+BeijingNow().ToString("yyyyMMdd-HHmmss")+".csv",
                    DefaultExt=".csv", Filter="CSV 文件 (*.csv)|*.csv", Title="导出筛选出的 "+snapshot.Length+" 条市场信号" };
                if(save.ShowDialog(Window)!=true) return;
                File.WriteAllText(save.FileName,EventCsv(snapshot),new UTF8Encoding(true));
                Say("已导出 "+snapshot.Length+" 条市场信号");
            }
            catch(Exception ex) { Say("无法导出市场信号 · "+ex.GetBaseException().Message); }
        }
    }
}
