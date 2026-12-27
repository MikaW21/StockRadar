using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        AiDesk assistant;
        AiBudget usage;
        AiCredentials credentials;
        internal AiClient aiClient;
        internal Window AiWindow { get { return assistant==null ? null : assistant.Panel; } }
        internal AiSnapshot AiData { get { return assistant==null ? null : assistant.Data; } }

        void SetupAi()
        {
            credentials=new AiCredentials(prefs.LocalFile);
            Bind("AiButton",()=>{
                if (Real && linkedCode!=null && linkWindow!=null && linkWindow.IsVisible) OpenAiLinked(linkedCode);
                else OpenDeskAi();
            });
        }

        void CloseAi()
        {
            if (assistant!=null) assistant.Panel.Close();
        }

        enum AiOrigin { Main, Linked, Chart, DeskChart, Alert }
        AiDesk GetDesk()
        {
            if (usage==null) usage=new AiBudget(prefs.LocalFile,BeijingNow());
            if (assistant==null) assistant=new AiDesk(this);
            return assistant;
        }

        internal void OpenAiSettings()
        {
            if (assistant==null) OpenAi(current);
            if (assistant!=null) { assistant.Activate(); assistant.Configure(); }
        }
        internal void OpenAi(Stock stock)
        {
            if (closed || stock==null || !Stocks.Contains(stock)) return;
            var desk=GetDesk();
            desk.Select(Real?stock.Symbol:stock.Code,stock.Name,AiOrigin.Main,"",true);
            desk.Activate();
        }

        void OpenAiChart(MarketRow row)
        {
            if (closed || !Real || row==null || !LinkOptions.ValidSymbol(row.Code)) return;
            var desk=GetDesk();
            var chart=row==selectedRow ? AiSnapshot.DescribeBars(candles,chartInterval,chartSource) : "";
            desk.Select(row.Code,row.Name,AiOrigin.Chart,chart,true);
            desk.Activate();
        }
        void OpenAiLinked(string symbol)
        {
            if (closed || !Real || !LinkOptions.ValidSymbol(symbol)) return;
            var desk=GetDesk();
            desk.Select(symbol,ImportName(symbol),AiOrigin.Linked,"",true);
            desk.Activate();
        }
        Button AlertAiButton(MarketEvent hit)
        {
            var button=ActionButton("AI 解读",()=>{
                if (!Real || closed || !LinkOptions.ValidSymbol(hit.Code)) return;
                var desk=GetDesk();
                desk.Select(hit.Code,ImportName(hit.Code),AiOrigin.Alert,"",true,hit);
                desk.Activate();
            },"Light");
            button.Name="EventAi";
            button.Foreground=B("#5145CD"); button.Background=B("#F1F0FF");
            button.BorderBrush=B("#E5E1FF"); button.Padding=new Thickness(7,2,7,2);
            button.IsEnabled=Real && LinkOptions.ValidSymbol(hit.Code);
            button.ToolTip="解读这条历史预警，核对后再发送";
            return button;
        }
        void FollowAiSelection(Stock stock)
        {
            if (assistant!=null && stock!=null && assistant.Tracks(AiOrigin.Main))
                assistant.Select(Real?stock.Symbol:stock.Code,stock.Name,AiOrigin.Main,"",false);
        }
        void FollowAiLinked(string symbol)
        {
            if (assistant!=null && assistant.Tracks(AiOrigin.Linked) && LinkOptions.ValidSymbol(symbol))
                assistant.Select(symbol,ImportName(symbol),AiOrigin.Linked,"",false);
        }
        void EndAiFollow()
        {
            if (assistant!=null) assistant.DetachLink();
        }

        sealed partial class AiDesk
        {
            readonly Radar ui;
            internal readonly Window Panel;
            internal AiSnapshot Data;
            readonly List<AiMessage> history=new List<AiMessage>();
            readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(8) };
            readonly StackPanel chat;
            readonly PriceChart demoChart=new PriceChart();
            readonly TextBox question;
            readonly Button send;
            readonly Grid desk,settings,details;
            string symbol, name, chart;
            MarketEvent chosen;
            AiOrigin origin;
            bool locked, expired, reading, previewed;
            int selection;
            CancellationTokenSource pending;
            AiBudget Budget { get { return ui.usage; } }
            AiCredentials Keys { get { return ui.credentials; } }
            T Part<T>(string id) where T: class { return (T)Panel.FindName(id); }
            Button Key(string id) { return Part<Button>(id); }
            TextBlock Label(string id) { return Part<TextBlock>(id); }
            void On(string id, Action run) { Key(id).Click+=delegate{ run(); }; }
            bool Busy { get { return pending!=null; } }
            internal bool Tracks(AiOrigin source) { return origin==source && !locked && !expired; }

            internal AiDesk(Radar owner)
            {
                ui=owner;
                using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("AiWindow.xaml"))
                    Panel=(Window)XamlReader.Load(stream);
                Panel.Icon=ui.Window.Icon;
                Panel.ShowInTaskbar=!ui.prefs.Custom;
                Panel.ShowActivated=!ui.prefs.Custom;
                WindowChrome.SetWindowChrome(Panel,new WindowChrome {
                    CaptionHeight=45,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0),
                    CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false });
                WindowChrome.SetIsHitTestVisibleInChrome(Part<StackPanel>("TitleKeys"),true);
                Panel.StateChanged+=delegate{
                    ((Border)Panel.Content).Margin=Panel.WindowState==WindowState.Maximized ?
                        SystemParameters.WindowResizeBorderThickness : new Thickness(0);
                };
                chat=Part<StackPanel>("Chat");
                Part<Grid>("DemoChart").Children.Add(demoChart);
                Part<StackPanel>("Range").SizeChanged+=delegate{ PlotRange(); };
                desk=Part<Grid>("Desk");settings=Part<Grid>("Settings");details=Part<Grid>("Details");
                question=Part<TextBox>("Question");
                send=Key("Send");
                On("Pin",()=>Pin(!Panel.Topmost));
                On("Close",Panel.Close);
                On("Config",()=>{ if (settings.IsVisible) Back(); else Configure(); });
                On("Follow",ToggleLock);
                On("Reload",()=>{ previewed=false; customStatus=false; Refresh(true); });
                On("Reset",()=>{ Reset(); Notify("对话已清空。"); });
                On("Official",()=>ui.ShowOfficial(Key("Official"),symbol));
                On("Evidence",Review);
                On("Return",Back);
                On("Overview",()=>Suggest("帮我解读这只股票的价格、成交量和均线。哪些数据还不足以判断？"));
                On("Risk",()=>Suggest("当前快照里有哪些值得关注的风险？哪些情况需要进一步核实？"));
                On("Explain",()=>Suggest(chosen==null?"请结合最近一次预警，说明触发的条件和时间，以及它与当前报价的关系。":EventQuestion));
                On("Send",()=>{ if (Busy) Stop(); else if (!Keys.Exists) Configure(); else Ask(); });
                question.TextChanged+=delegate{
                    Label("Placeholder").Visibility=Visible(question.Text.Length==0);
                    Key("Reset").IsEnabled=!Busy && (chat.Children.Count!=0 || question.Text.Length!=0);
                };
                question.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
                    if (e.Key==System.Windows.Input.Key.Enter && Keyboard.Modifiers==ModifierKeys.Control)
                    {
                        e.Handled=true;
                        if (!Busy && !e.IsRepeat) { if (Keys.Exists) Ask(); else Configure(); }
                    }
                };
                Panel.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                    if (e.Key!=System.Windows.Input.Key.Escape) return;
                    e.Handled=true;
                    if (settings.IsVisible || details.IsVisible) Back();
                    else if (Busy) Stop();
                    else Panel.Close();
                };
                SetupSettings();
                Panel.Closed+=delegate{
                    expired=true; ++selection; timer.Stop(); Cancel();
                    Part<PasswordBox>("Key").Clear(); history.Clear(); chat.Children.Clear();
                    if (ui.assistant==this) ui.assistant=null;
                };
                timer.Tick+=delegate{
                    if (!expired && !Busy && !reading && !previewed && desk.IsVisible && Panel.WindowState!=WindowState.Minimized)
                        Refresh(false);
                };
            }

            internal void Activate()
            {
                if (!Panel.IsVisible)
                {
                    var area=SystemParameters.WorkArea;
                    Panel.Width=Math.Min(Panel.Width,area.Width);
                    Panel.Height=Math.Min(Panel.Height,area.Height-12);
                    Panel.Top=area.Top+Math.Max(0,(area.Height-Panel.Height)/2);
                    Panel.Left=Math.Max(area.Left,area.Right-Panel.Width-16);
                    if (origin==AiOrigin.Linked && ui.linkWindow!=null)
                    {
                        var w=ui.linkWindow;
                        if (w.Left-Panel.Width-10>=area.Left) Panel.Left=w.Left-Panel.Width-10;
                        else if (w.Left+w.Width+Panel.Width+10<=area.Right) Panel.Left=w.Left+w.Width+10;
                        Pin(true);
                    }
                    Panel.Show(); timer.Start();
                }
                if (Panel.WindowState==WindowState.Minimized) Panel.WindowState=WindowState.Normal;
                if (!ui.prefs.Custom) Panel.Activate();
            }

            void Pin(bool on)
            {
                Panel.Topmost=on;
                Key("Pin").Content=on?"取消置顶":"置顶";
                Key("Pin").Background=B(on?"#36517A":"Transparent");
            }
            internal void DetachLink()
            {
                if (origin==AiOrigin.Linked) { locked=true; UpdateFollow(); }
            }
            internal void ChartReady(string id,bool inline=false)
            {
                if (expired || origin!=(inline?AiOrigin.DeskChart:AiOrigin.Chart) || symbol!=id) return;
                if (Busy || previewed || settings.IsVisible)
                {
                    Notify("K 线已切换周期。本轮仍用先前快照，点「刷新」可重新读取。",true);
                    return;
                }
                Select(id,name,origin,inline?ui.DeskEvidence(id):AiSnapshot.DescribeBars(ui.candles,ui.chartInterval,ui.chartSource),true);
            }
            void UpdateFollow()
            {
                var f=Key("Follow");
                f.Content=locked?"已锁定":origin==AiOrigin.Linked?"跟随联动":"跟随选股";
                f.ToolTip=locked?"恢复跟随当前选择":"点击锁定此股。切股将清空对话，取消未完成的请求";
                f.Foreground=B(locked?"#935309":"#2857B0");
                f.Background=B(locked?"#FFF3DA":"#EDF2FF");
            }
            void ToggleLock()
            {
                if (locked)
                {
                    locked=false;
                    if (origin==AiOrigin.Linked && ui.linkedCode!=null) ui.OpenAiLinked(ui.linkedCode);
                    else ui.OpenAi(ui.current);
                }
                else locked=true;
                UpdateFollow();
            }

            const string EventQuestion="请解释选中的这次历史预警，区分触发时的条件与当前快照，并说明哪些信息还缺失。";
            internal void Select(string id,string display,AiOrigin from,string bars,bool direct,MarketEvent highlight=null)
            {
                if (expired || string.IsNullOrWhiteSpace(id)) return;
                bool changed=symbol!=id;
                if (!changed && !direct) return;
                if (direct && settings.IsVisible) { NotifySettings("请先保存或返回看盘，再切换股票。"); return; }
                if (!changed && Busy)
                {
                    Notify("正在解读本轮快照。请在完成或取消后重新打开其他周期。");
                    return;
                }
                bool stopped=changed && Busy;
                bool newEvent=highlight!=chosen;
                if (changed || origin!=from || chart!=bars || newEvent)
                {
                    ++selection; reading=false; Data=null; previewed=false;
                    if (changed || newEvent) Reset();
                    if (details.IsVisible) Back();
                }
                chosen=highlight; origin=from; symbol=id; name=display; chart=bars;
                locked=origin==AiOrigin.Chart || origin==AiOrigin.DeskChart || origin==AiOrigin.Alert;
                if (chosen!=null && question.Text.Length==0) Suggest(EventQuestion);
                UpdateFollow();
                if (direct && details.IsVisible) Back();
                if (changed || !Busy)
                {
                    previewed=false;
                    customStatus=false;
                    Refresh(true);
                }
                if (stopped) Notify("已切换股票，上一笔请求已取消。已发送的请求可能计费。",true);
            }

            async void Refresh(bool manual)
            {
                if (expired || reading || Busy || string.IsNullOrEmpty(symbol)) return;
                if (manual && origin==AiOrigin.Chart && ui.selectedRow!=null && ui.selectedRow.Code==symbol && ui.candles!=null)
                    chart=AiSnapshot.DescribeBars(ui.candles,ui.chartInterval,ui.chartSource);
                if (manual && origin==AiOrigin.DeskChart)
                {
                    string visible=ui.DeskEvidence(symbol);
                    if (visible.Length>0)chart=visible;
                }
                var host=ui.scanner;
                int token=selection;
                reading=true;
                try
                {
                    if (Data==null || !ui.Real || host==null) Apply(null);
                    if (ui.Real && host!=null)
                    {
                        var snap=await host.Request("inspect","code="+symbol);
                        if (expired || token!=selection || host!=ui.scanner || Busy || previewed) return;
                        Apply(snap);
                    }
                }
                catch (Exception)
                {
                    if (!expired && token==selection) Notify("无法更新本地快照，请稍后再试。",true);
                }
                finally { if (!expired && token==selection) { reading=false; PaintActions(); } }
            }

            void Apply(MarketReport snapshot)
            {
                var stock=ui.Stocks.FirstOrDefault(s=>(ui.Real?s.Symbol:s.Code)==symbol);
                var local=ui.alerts.FirstOrDefault(s=>s.Stock!=null && (ui.Real?s.Stock.Symbol:s.Stock.Code)==symbol);
                var time=ui.Real?ui.BeijingNow():ui.update;
                string label=name;
                if (ui.Real && ui.importRoster.ContainsKey(symbol)) label=ui.ImportName(symbol);
                Data=AiSnapshot.Create(symbol,label,ui.Real,time,ui.paused,stock,snapshot,local,chart,chosen);
                Part<Grid>("DemoChart").Visibility=Visible(!ui.Real && stock!=null);
                if (!ui.Real && stock!=null) demoChart.Update(stock.Points,stock.PreviousClose);
                Paint();
            }
        }
    }
}
