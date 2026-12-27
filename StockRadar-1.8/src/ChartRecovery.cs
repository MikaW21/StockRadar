using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        // The real scanner validates the full series. The in-memory copy is for
        // explicitly revisiting an earlier chart, never for trading signals.
        internal Func<string,string,Task<MarketReport>> ChartReader {get;set;}
        sealed class RecentChart
        {
            internal string Code;
            internal int Period;
            internal DateTime ReadAt;
            internal MarketReport Data;
        }
        readonly List<RecentChart> recentCharts=new List<RecentChart>();

        RecentChart FindChart(int period,string symbol=null)
        {
            var now=BeijingNow();
            recentCharts.RemoveAll(c=>c.ReadAt>now || now-c.ReadAt>TimeSpan.FromMinutes(30));
            return recentCharts.FirstOrDefault(c=>c.Code==(symbol??selectedRow.Code) && c.Period==period);
        }
        void RememberChart(string symbol,int period,MarketReport report)
        {
            var previous=FindChart(period,symbol);
            if (previous!=null) recentCharts.Remove(previous);
            recentCharts.Insert(0,new RecentChart {
                Code=symbol,Period=period,ReadAt=BeijingNow(),
                Data=new MarketReport{Bars=report.Bars,Source=report.Source}
            });
            if (recentCharts.Count>24) recentCharts.RemoveAt(24);
        }
        void ChartMessage(int period,int id,bool stopped)
        {
            var box=candleMessage;
            box.Children.Clear();
            box.Visibility=Visibility.Visible;
            var title=Txt(paused?"监控已暂停":stopped?frameNames[period]+" 行情暂不可用":"正在加载 "+frameNames[period]+"…",17,DeskInk,true);
            title.HorizontalAlignment=HorizontalAlignment.Center;
            box.Children.Add(title);
            var hint=Txt(paused?"请先继续监控，再点击图表周期。":stopped?
                "可以重试、切换周期，或点右上角的「官网行情」核对。":
                selectedRow.Name+"   "+selectedRow.Code.ToUpperInvariant(),13,DeskMuted);
            hint.Margin=new Thickness(0,10,0,14);
            hint.HorizontalAlignment=HorizontalAlignment.Center;
            box.Children.Add(hint);
            if (!stopped || paused) return;
            var actions=new StackPanel{ Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center };
            var retry=ActionButton("重试 "+frameNames[period],()=>{
                if (id==overlayId && !closed && Real) LoadCandles(period);
            },"Primary");
            retry.Name="RetryChart";
            actions.Children.Add(retry);
            var previous=FindChart(period);
            if (previous!=null)
            {
                var replay=ActionButton("查看上次快照  "+previous.ReadAt.ToString("HH:mm:ss"),()=>{
                    if (id!=overlayId || closed || !Real || selectedRow==null) return;
                    if (FindChart(period)!=previous) { ChartMessage(period,id,true); return; }
                    PresentChart(period,previous.Data,true);
                },"Light");
                MarketButton(replay); replay.Height=34;
                replay.Name="PreviousChart";
                replay.ToolTip="本次运行中读取的历史图表，最后一根截至 "+previous.Data.Bars.Last().Time;
                replay.Margin=new Thickness(10,0,0,0);
                actions.Children.Add(replay);
            }
            box.Children.Add(actions);
        }
    }
}
