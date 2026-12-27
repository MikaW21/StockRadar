using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        // The trading surface can be dark while forms, settings and dialog windows
        // keep their own high-contrast light palette. Only chart brushes are shared.
        bool Night { get { return prefs.View.Night; } }
        string DeskInk { get { return Night?"#E4ECF8":Ink; } }
        string DeskMuted { get { return Night?"#9AABC2":"#60718B"; } }
        string DeskBlue { get { return Night?"#7DBAFF":"#195CCB"; } }
        string DeskLine { get { return Night?"#26364C":"#DFE6EF"; } }
        string DeskChosen { get { return Night?"#1D395E":"#E6F0FF"; } }
        string DeskHover { get { return Night?"#1A2A40":"#F2F6FC"; } }
        string DeskTone(double value)
        {
            if(double.IsNaN(value) || Math.Abs(value)<.005)return DeskMuted;
            if(!Night)return Sign(value);
            return value>0?new[]{"#FF6C75","#33D7A0","#FFB85D"}[prefs.View.Scheme]:
                new[]{"#33D7A0","#FF6C75","#7AB5FF"}[prefs.View.Scheme];
        }
        string DeskRowColor(Stock stock,bool over)
        {
            return stock==current?DeskChosen:over?DeskHover:"Transparent";
        }
        void DeskResource(string key,string value) { Window.Resources["Desk"+key]=B(value); }
        void DeskHint(string id,string text)
        {
            var key=Btn(id);
            key.ToolTip=text;
            AutomationProperties.SetName(key,text);
        }
        void SetDeskPalette()
        {
            DeskResource("Ink",DeskInk); DeskResource("Muted",DeskMuted);
            DeskResource("Line",DeskLine); DeskResource("Blue",DeskBlue); DeskResource("Chosen",DeskChosen);
            DeskResource("Back",Night?"#0C1422":"#EEF2F7");
            DeskResource("Paper",Night?"#121E2F":"#FFFFFF");
            DeskResource("Sub",Night?"#17263A":"#F6F8FC");
            DeskResource("Toggle",Night?"#1F3047":"#DBE4F1");
            DeskResource("Border",Night?"#344760":"#C4D0E0");
            DeskResource("Violet",Night?"#C1B5FF":"#5142BB");
            DeskResource("VioletFill",Night?"#2B2C50":"#F0EEFF");
            Btn("DeskSingle").Content=WithIcon("M3,4 H21 V20 H3 Z M7,15 L11,10 14,13 18,8","单股",deskCompare?DeskMuted:DeskBlue,false,16);
            Btn("DeskFour").Content=WithIcon("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z","四股同列",deskCompare?DeskBlue:DeskMuted,false,16);
            foreach(var b in new[]{Btn("DeskSingle"),Btn("DeskFour")})
            {
                bool on=(b==Btn("DeskFour"))==deskCompare;
                b.Background=on ? B(Night?"#294767":"White") : Brushes.Transparent;
                b.Foreground=B(on?DeskBlue:DeskMuted);
                b.FontWeight=on?FontWeights.DemiBold:FontWeights.Normal;
            }
            Btn("DeskTheme").Content=Icon(Night?
                "M17,12 A5,5 0 1 0 7,12 A5,5 0 1 0 17,12 M12,1 V4 M12,20 V23 M1,12 H4 M20,12 H23 M4,4 L6,6 M18,18 L20,20 M4,20 L6,18 M18,6 L20,4":
                "M20,15 A9,9 0 0 1 9,3 A9,9 0 1 0 20,15",DeskMuted,18);
            DeskHint("DeskTheme",Night?"切换到浅色盘面":"切换到深色盘面");
            Btn("DeskDensity").Content=Icon(prefs.View.Dense?"M3,5 H21 M3,12 H21 M3,19 H21":
                "M3,4 H21 M3,9 H21 M3,14 H21 M3,19 H21",DeskMuted,17);
            DeskHint("DeskDensity",prefs.View.Dense?"恢复标准行距":"切换紧凑行距，显示更多股票");
            Btn("Float").Content=WithIcon(Pop,"悬浮窗",DeskMuted,false,16);
            Btn("Copy").Content=Icon(CopyIcon,DeskMuted,16);
            Btn("RemoveStock").Content=Icon("M4,6 H20 M10,3 H14 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",DeskMuted,16);
            Btn("Refresh").Content=Icon("M21,4 V10 H15 M20,9 A8.5,8.5 0 1 0 20,16",DeskBlue,17);
            Btn("PeriodRefresh").Content=Icon("M21,4 V10 H15 M20,9 A8.5,8.5 0 1 0 20,16",DeskMuted,16);
            Btn("BoardBefore").Content=Icon("M15,5 L8,12 15,19",DeskBlue,17);
            Btn("BoardAfter").Content=Icon("M9,5 L16,12 9,19",DeskBlue,17);
            Btn("HomeAi").Content=WithIcon("M10,3 Q11,12 20,13 Q11,14 10,23 Q9,14 1,13 Q10,12 10,3 Z M19,1 V7 M16,4 H22","AI 解读",Night?"#C1B5FF":"#5544CA",false,15);
            Btn("HomeK").Content=WithIcon("M3,10 V4 H9 M15,4 H21 V10 M21,14 V20 H15 M9,20 H3 V14","K 线",DeskBlue,false,16);
            Btn("HomeOfficial").Content=WithIcon("M10,5 H4 V20 H19 V14 M14,4 H20 V10 M10,14 L20,4","官网行情",DeskMuted,false,14);
            Btn("Groups").Tag=null;
            chart.Terminal=true;
            chart.Night=Night;
            chart.SetColors(DeskTone(1),DeskTone(-1));
            inlinePlot.Night=Night;
            inlinePlot.NightUp=B(DeskTone(1)); inlinePlot.NightDown=B(DeskTone(-1));
            inlinePlot.InvalidateVisual();
            foreach(var row in quotes.Values)
            {
                row.Border.BorderBrush=B(DeskLine);
                row.Marker.Background=B(DeskBlue);
                row.Name.Foreground=B(DeskInk);
            }
            PaintDeskStatus();
            UpdateDeskAlert();
            RefreshTabStrip();
            HeaderLayout();
        }

        void SetupDesk()
        {
            var area=Find<Grid>("Workspace");
            var splitter=Find<GridSplitter>("DeskSplit");
            Action applyWidth=()=>{
                double part=prefs.View.ListPercent;
                area.ColumnDefinitions[0].Width=new GridLength(part,GridUnitType.Star);
                area.ColumnDefinitions[2].Width=new GridLength(100-part,GridUnitType.Star);
            };
            applyWidth();
            Action storeWidth=()=>{
                if(area.ActualWidth<100)return;
                int width=(int)Math.Round(area.ColumnDefinitions[0].ActualWidth*100/(area.ActualWidth-10));
                prefs.View.ListPercent=Math.Max(28,Math.Min(65,width));
                applyWidth(); Save();
            };
            splitter.DragCompleted+=delegate { storeWidth(); };
            splitter.KeyUp+=(o,e)=>{ if(e.Key==Key.Left || e.Key==Key.Right) storeWidth(); };
            splitter.MouseDoubleClick+=(o,e)=>{ prefs.View.ListPercent=44; applyWidth();Save();e.Handled=true; };
            splitter.MouseEnter+=delegate {splitter.Background=B(DeskChosen);};
            splitter.MouseLeave+=delegate {splitter.Background=Brushes.Transparent;};
            area.SizeChanged+=delegate { SizeDesk(); };
            Find<Grid>("DeskQuote").SizeChanged+=delegate { SizeDesk(); };
            Find<ScrollViewer>("QuotesScroll").SizeChanged+=delegate {SizeDesk();};
            Bind("DeskSingle",()=>ChooseBoard(false));
            Bind("DeskFour",()=>ChooseBoard(true));
            Bind("DeskTheme",()=>{ prefs.View.Night=!Night; SetDeskPalette(); RenderQuotes(); Save(); });
            Bind("DeskDensity",()=>{
                prefs.View.Dense=!prefs.View.Dense;
                foreach(var r in quotes.Values)FormatRow(r);
                SetDeskPalette(); RenderQuotes(); BringCurrent(); Save();
            });
            Bind("DeskLatest",()=>{if(alerts.Count>0)Locate(alerts[0].Stock);});
            SetupBoard();
            SetupInlineChart();
        }
        void BringCurrent()
        {
            Row row;
            if (quotes.TryGetValue(current,out row) && row.Border.IsVisible) row.Border.BringIntoView();
        }
        void PaintDeskStatus()
        {
            Btn("Scope").Content=WithIcon(null,scopes[prefs.Scope],DeskBlue,true);
            Btn("Pause").Content=Icon(paused?"M6,4 L20,12 6,20 Z":"M6,5 H9 V19 H6 Z M15,5 H18 V19 H15 Z",paused?DeskBlue:DeskMuted,15,true);
            var updated=Label("Updated");
            updated.Foreground=B(updated.Text.StartsWith("旧报价")?(Night?"#FFC15D":"#A25A00"):DeskMuted);
            var e=Label("EmptyText");
            if(e.Text.Contains("\n"))e.Text=e.Text.Replace("\n","  ·  ");
        }
        void UpdateDeskAlert()
        {
            var key=Btn("DeskLatest");
            key.Visibility=Visible(alerts.Count>0);
            if(alerts.Count==0){key.Content=null;return;}
            var x=alerts[0];
            var text=x.Time.ToString("HH:mm:ss")+"     "+x.Stock.Name+"  "+x.Stock.Code+"     "+x.Kind+"     "+Number(x.Price)+"   "+Pct(x.Change);
            var label=Txt(text,13,DeskInk,true);
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            key.Content=label;
            key.ToolTip=text+"\n"+x.Detail+"\n点击定位到行情";
        }
        int lineMode=-1;
        void SizeDesk()
        {
            var desk=Find<Grid>("Workspace");
            double left=desk.ColumnDefinitions[0].ActualWidth;
            double right=desk.ColumnDefinitions[2].ActualWidth;
            if(left<=0||right<=0)return;
            int layout=left<451?0:left<528?1:2;
            if(layout!=lineMode)
            {
                lineMode=layout;
                if(quotes.Count>0) HeaderLayout();
            }
            double width=desk.ActualWidth;
            bool tight=width<1040;
            Label("ScopeCaption").Visibility=Visible(!tight);
            foreach(var n in new[]{"Watched","Universe"})
            {
                Btn(n).FontSize=left<440?13:14;
                Btn(n).Padding=new Thickness(left<440?5:9,0,left<440?5:9,0);
            }
            double search=left<403?102:left<467?125:left<528?143:155;
            Find<Border>("SearchBox").Width=search;
            Label("Hint").Text=search<145?"名称 / 代码":"名称 / 代码   Ctrl F";
            Btn("Groups").MaxWidth=Math.Max(54,Math.Min(140,left-search-(left<440?180:209)));
            Label("StockName").MaxWidth=Math.Max(90,Math.Min(190,right-(Real?346:270)));
            Label("StockName").FontSize=right<502?16:19;
            Stack("DeskRatioBox").Visibility=Visible(right>=575);
            Stack("AmplitudeBox").Visibility=Visible(right>=504);
            Label("EmptyText").MaxWidth=Math.Min(530,Math.Max(250,width-412));
            Label("DeskGesture").Visibility=Visible(right>540);
            foreach(Button key in Stack("PeriodTabs").Children.OfType<Button>())
                key.Padding=new Thickness(right<505?5:9,2,right<505?5:9,2);
        }
    }
}
