using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        // -1 is the intraday price series. Other indices match the full chart.
        internal int deskPeriod=-1;
        int shownPeriod=-2, deskGeneration;
        string shownSymbol;
        bool wantsChart, readingChart, chartError;
        internal MarketReport inlineSeries;
        readonly CandlePlot inlinePlot=new CandlePlot();
        bool tabsReal;
        void SetupInlineChart()
        {
            Find<Grid>("DeskBars").Children.Add(inlinePlot);
            Bind("DeskRetry",()=>SelectPeriod(deskPeriod,true));
            Bind("PeriodRefresh",()=>SelectPeriod(deskPeriod,true));
        }
        void RefreshTabStrip()
        {
            var bar=Stack("PeriodTabs");
            bar.Children.Clear();
            tabsReal=Real && scannerEnabled;
            for(int i=-1;i<(tabsReal?frameNames.Length:0);i++)
            {
                int id=i;
                var key=ActionButton(i<0?"分时":frameNames[i],()=>SelectPeriod(id));
                key.Name=i<0?"DeskTime":"DeskBar"+i;
                key.Tag=i;
                key.Padding=new Thickness(9,2,9,2);
                key.Height=28;
                key.FontSize=13;
                key.ToolTip=i<0?"分时图（F5 切换）":i==0?"前复权日线（F5 切换）":"不复权 "+frameNames[i]+"钟 K 线";
                bar.Children.Add(key);
            }
            if(!tabsReal)
                bar.Children.Add(Spaced(Txt(Real?"腾讯分时":"模拟行情  ·  每 2 秒更新",12,DeskMuted),11));
            StylePeriods();
        }
        void StylePeriods()
        {
            foreach(Button key in Stack("PeriodTabs").Children.OfType<Button>())
            {
                bool active=(int)key.Tag==deskPeriod;
                key.Foreground=B(active?DeskBlue:DeskMuted);
                key.Background=active?B(DeskChosen):Brushes.Transparent;
                key.FontWeight=active?FontWeights.DemiBold:FontWeights.Normal;
            }
            Btn("PeriodRefresh").Visibility=Visible(deskPeriod>=0 && Real);
        }
        internal void SelectPeriod(int period,bool force=false)
        {
            if(period< -1 || period>=frames.Length || (period>=0 && (!Real || !scannerEnabled)))return;
            if(deskCompare)ChooseBoard(false);
            if(period==deskPeriod && !force && !chartError)return;
            deskPeriod=period; shownPeriod=-2;
            SyncInline();
        }
        void ResetDesk()
        {
            EndDeskRequest();
            deskCompare=false;deskPeriod=-1;
            shownSymbol=null;shownPeriod=-2;
            inlineSeries=null;
            visibleList.Clear();
            Array.Clear(boardStocks,0,boardStocks.Length);
            SetDeskPalette();
        }
        void EndDeskRequest()
        {
            ++deskGeneration;
            if(wantsChart || readingChart || chartError)shownPeriod=-2;
            wantsChart=false;
        }
        string DeskEvidence(string symbol)
        {
            if(!Real || deskCompare || deskPeriod<0 || shownPeriod!=deskPeriod || inlineSeries==null ||
                shownSymbol!=symbol || current.Symbol!=symbol) return "";
            return AiSnapshot.DescribeBars(inlineSeries.Bars,frameNames[deskPeriod],inlineSeries.Source);
        }
        void OpenDeskAi()
        {
            if(Real && page==0 && !deskCompare && deskPeriod>=0)
            {
                var facts=DeskEvidence(current.Symbol);
                if(facts.Length!=0)
                {
                    var prompt=GetDesk();
                    prompt.Select(current.Symbol,current.Name,AiOrigin.DeskChart,facts,true);
                    prompt.Activate();
                    return;
                }
            }
            OpenAi(current);
        }
        void SetDeskNote(string title,string action)
        {
            Label("DeskSource").Text=title;
            Label("DeskSource").ToolTip=title;
            Label("DeskGesture").Text=action;
        }
        void SyncInline()
        {
            if(page!=0 || deskCompare)return;
            if(!Real || !scannerEnabled)deskPeriod=-1;
            if(tabsReal!=(Real && scannerEnabled)) {RefreshTabStrip(); SizeDesk();}
            bool time=deskPeriod<0;
            Find<Grid>("Plot").Visibility=Visible(time);
            if(!time) Label("PlotHint").Visibility=Visibility.Collapsed;
            if(time)
            {
                if(shownPeriod!=-1) {EndDeskRequest(); StylePeriods();}
                shownPeriod=-1;shownSymbol=null;inlineSeries=null;chartError=false;
                Label("PlotHint").Visibility=Visible(!HasPrice(current));
                Find<Grid>("DeskBars").Visibility=Visibility.Collapsed;
                Stack("DeskLoading").Visibility=Visibility.Collapsed;
                Btn("HomeAi").IsEnabled=true;
                Btn("HomeAi").ToolTip="用当前股票的行情快照提问";
                SetDeskNote(Real?(HasPrice(current)?"腾讯分时  ·  "+current.QuoteTime.ToString("yyyy-MM-dd")+"  ·  基准为昨收":"腾讯分时  ·  等待报价"):"离线模拟  ·  虚构行情",
                    Real&&scannerEnabled?"F5 切换分时 / K 线":"↑ ↓ 切换股票");
                return;
            }
            if(current.Symbol==shownSymbol && deskPeriod==shownPeriod)return;
            EndDeskRequest();
            StylePeriods();
            chartError=false;inlineSeries=null;
            shownPeriod=deskPeriod;shownSymbol=current.Symbol;
            inlinePlot.Set(null);
            Find<Grid>("DeskBars").Visibility=Visibility.Collapsed;
            if(paused || scanner==null)
            {
                ShowInlineError(paused?"监控已暂停，恢复后可获取 K 线":"扫描引擎尚未连接，请稍后重试");
                return;
            }
            Btn("HomeAi").IsEnabled=false;
            Btn("PeriodRefresh").IsEnabled=false;
            Stack("DeskLoading").Visibility=Visibility.Visible;
            Label("DeskReason").Text="正在加载 "+current.Name+" 的"+frameNames[deskPeriod]+"…";
            Btn("DeskRetry").Visibility=Visibility.Collapsed;
            SetDeskNote(deskPeriod==0?"日 K  ·  前复权":"分钟 K  ·  不复权","等待行情");
            QueueChart(deskGeneration,shownSymbol,deskPeriod);
        }
        void ShowInlineError(string why)
        {
            chartError=true;
            Stack("DeskLoading").Visibility=Visibility.Visible;
            Label("DeskReason").Text=why;
            Btn("DeskRetry").Visibility=Visible(!paused);
            Btn("PeriodRefresh").IsEnabled=!paused;
            Btn("HomeAi").IsEnabled=true;
            Btn("HomeAi").ToolTip="当前没有 K 线，仅解读已有股票快照";
            SetDeskNote("图表未更新  ·  "+frameNames[deskPeriod],"可切回分时或核对官网行情");
        }
        // Debounce rapid keyboard selection, then allow only one chart request
        // at a time. Late responses can never replace a different symbol/period.
        async void QueueChart(int ticket,string symbol,int period)
        {
            wantsChart=true;
            var host=scanner;
            await Task.Delay(195);
            while(ticket==deskGeneration && readingChart && !closed)await Task.Delay(75);
            if(closed || ticket!=deskGeneration || page!=0 || paused || deskCompare || host!=scanner || !Real || current.Symbol!=symbol)return;
            readingChart=true;
            wantsChart=false;
            MarketReport result;
            try
            {
                result=ChartReader==null ? await host.Request("candles","code="+symbol+"&period="+frames[period]) :
                    await ChartReader(symbol,frames[period]);
            }
            catch(Exception){result=null;}
            finally {readingChart=false;}
            if(closed || ticket!=deskGeneration || page!=0 || paused || deskCompare || host!=scanner || !Real ||
                current.Symbol!=symbol || period!=deskPeriod)return;
            if(result==null || result.Bars==null || result.Bars.Length==0)
            {
                ShowInlineError(result!=null && !string.IsNullOrWhiteSpace(result.Error)?result.Error:"没有收到此周期的有效 K 线");
                return;
            }
            inlineSeries=result;
            RememberChart(symbol,period,result);
            inlinePlot.Set(result.Bars);
            Find<Grid>("DeskBars").Visibility=Visibility.Visible;
            Stack("DeskLoading").Visibility=Visibility.Collapsed;
            Btn("HomeAi").IsEnabled=Btn("PeriodRefresh").IsEnabled=true;
            Btn("HomeAi").ToolTip="随本次提问带入当前 "+frameNames[period]+" 图表快照";
            var source=result.Source+"  ·  "+result.Bars.Length+" 根  ·  截至 "+result.Bars.Last().Time;
            SetDeskNote(source,"滚轮缩放  ·  拖动平移");
            if(assistant!=null)assistant.ChartReady(symbol,true);
        }
    }
}
