using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        const string BellIcon = "M5,10 A7,7 0 0 1 19,10 V14 L21,17 H3 L5,14 Z M10,20 Q12,23 14,20 M12,1 V3";
        readonly DispatcherTimer popupClock = new DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
        internal Window marketToast;
        int popupEpoch, popupTotal, popupSeconds, popupSize, popupPosition;
        bool readingPopups, readAgain, previewing, pendingPaint;
        NoticeItem[] visibleSignals;
        DispatcherTimer popupExpiry;
        StackPanel popupBody;

        void ResetMarketPopups()
        {
            popupEpoch++;
            readingPopups=readAgain=false;
            if (marketToast!=null) marketToast.Close();
            StopNoticeVoice();
        }
        void SetDesktopPopup(bool on)
        {
            if (prefs.Popup==on) return;
            prefs.Popup=on;
            if (marketToast!=null) marketToast.Close();
            if (!on && toast!=null) toast.Close();
            // The master switch controls windows only. Sound and speech remain independent.
            if (on)
            {
                popupEpoch++;
                readingPopups=readAgain=false;
                ReadMarketPopups(true);
            }
        }

        // The worker can notify the UI again before a previous batch has returned.
        // Drain once more in that case, without building up redundant reads.
        async void ReadMarketPopups(bool discard=false)
        {
            if (closed || !Real || paused || scanner==null) return;
            if (readingPopups) {readAgain=true;return;}
            if (!discard && (scanAction || pendingPause || pendingAction=="resume" || report==null || report.Config==null ||
                !report.Config.Rules.Any(WantsNotice))) return;
            var host=scanner;
            int id=popupEpoch;
            readingPopups=true;
            try
            {
                var batch=await host.Request("popups");
                if (closed || host!=scanner || id!=popupEpoch || paused || !Real) return;
                if (!string.IsNullOrEmpty(batch.Error))
                {
                    scanError=batch.Error;
                    scanBroken=true;
                    PaintScanStatus();
                    RequestView();
                    return;
                }
                if (!discard) ReceiveMarketPopups(batch);
            }
            finally
            {
                if (id==popupEpoch)
                {
                    readingPopups=false;
                    if (readAgain) {readAgain=false;ReadMarketPopups();}
                }
            }
        }

        void RestartExpiry()
        {
            popupExpiry.Stop();
            if (popupSeconds<=0 || marketToast.IsMouseOver) return;
            popupExpiry.Interval=TimeSpan.FromSeconds(popupSeconds);
            popupExpiry.Start();
        }
        void PresentMarketPopup(IEnumerable<NoticeItem> incoming,int total,bool demo)
        {
            if (marketToast!=null && previewing) marketToast.Close();
            if (marketToast==null)
            {
                popupBody=new StackPanel();
                var w=Tool(demo?"StockRadar · 弹窗预览":"StockRadar · 全市场预警",410,172,popupBody);
                marketToast=w;
                previewing=demo;
                popupTotal=0;
                visibleSignals=new NoticeItem[0];
                var timer=new DispatcherTimer();
                popupExpiry=timer;
                timer.Tick+=delegate { w.Close(); };
                w.MouseEnter+=delegate { timer.Stop(); };
                w.MouseLeave+=delegate {
                    if (w!=marketToast || !w.IsVisible) return;
                    if (pendingPaint) PaintMarketPopup();
                    RestartExpiry();
                };
                w.Closed+=delegate {
                    timer.Stop();
                    if (marketToast!=w) return;
                    popupExpiry=null; marketToast=null; popupBody=null; visibleSignals=null;
                    pendingPaint=previewing=false;
                };
            }
            popupTotal+=total;
            visibleSignals=NoticeItem.Rows(incoming.Concat(visibleSignals));
            // Never change the stock under the pointer while the user works with the popup.
            if (marketToast.IsMouseOver) { pendingPaint=true; return; }
            PaintMarketPopup();
            if (!marketToast.IsVisible) marketToast.Show();
            RestartExpiry();
        }

        void PositionMarketPopup()
        {
            if (marketToast==null) return;
            var area=SystemParameters.WorkArea;
            bool left=popupPosition==1 || popupPosition==3;
            bool top=popupPosition>=2;
            double x=left?area.Left+12:area.Right-marketToast.Width-12;
            double y=top?area.Top+12:area.Bottom-marketToast.Height-12;
            var windows=new[]{toast,mini,signalWindow,linkWindow};
            foreach (var other in windows)
            {
                if (other==null || double.IsNaN(other.Left) || double.IsNaN(other.Top)) continue;
                var candidate=new Rect(x,y,marketToast.Width,marketToast.Height);
                var reserved=new Rect(other.Left,other.Top,other.Width,other.Height);
                if (!candidate.IntersectsWith(reserved)) continue;
                double newY=top?reserved.Bottom+2:reserved.Top-marketToast.Height-2;
                if (newY>=area.Top && newY+candidate.Height<=area.Bottom &&
                    !windows.Any(w=>w!=null && w!=other && !double.IsNaN(w.Left) && !double.IsNaN(w.Top) &&
                        new Rect(x,newY,candidate.Width,candidate.Height).IntersectsWith(new Rect(w.Left,w.Top,w.Width,w.Height))))
                    y=newY;
                else x=left?reserved.Right+2:reserved.Left-marketToast.Width-2;
            }
            marketToast.Left=Math.Max(area.Left,Math.Min(area.Right-marketToast.Width,x));
            marketToast.Top=Math.Max(area.Top,Math.Min(area.Bottom-marketToast.Height,y));
        }
        void PaintMarketPopup()
        {
            pendingPaint=false;
            var leader=visibleSignals[0].Options;
            popupSize=leader.Size<0?prefs.View.Size:leader.Size;
            popupPosition=leader.Position<0?prefs.View.Position:leader.Position;
            popupSeconds=visibleSignals.Any(h=>h.Options.Seconds<0)?-1:leader.Seconds==0?prefs.Seconds:leader.Seconds;
            int w=popupSize==1?364:popupSize==2?504:410;
            int rowHeight=popupSize==1?55:popupSize==2?80:66;
            int offset=popupSize==1?-1:popupSize==2?3:0;
            string color=leader.Level==0?Blue:leader.Level==1?"#A35C06":Red;
            var box=popupBody.Children;
            box.Clear();
            var header=new DockPanel { Height=32 };
            header.Children.Add(CloseButton(marketToast));
            var badge=Txt(previewing?"预览":"共 "+popupTotal.ToString("N0")+" 条",12+offset,previewing?"#9C5B04":Blue,true);
            var chip=new Border { Child=badge, Background=B(previewing?"#FFF1D4":Pale), CornerRadius=new CornerRadius(5),
                VerticalAlignment=VerticalAlignment.Center, Padding=new Thickness(7,2,7,2) };
            string title=leader.Level==0?"全市场预警":noticeLevels[leader.Level]+"预警";
            header.Children.Add(H(Icon(BellIcon,color,18),Spaced(Txt("StockRadar",14+offset,Ink,true),7,10),
                Txt(title,14+offset,color,true),Spaced(chip,9)));
            box.Add(header);
            foreach (var item in visibleSignals) box.Add(PopupRow(item,rowHeight,offset));
            var foot=new DockPanel { Height=36 };
            if (previewing)
                foot.Children.Add(Txt("示例数据，仅供预览，不写入预警记录",13+offset,"#915D13"));
            else
            {
                var all=ActionButton("查看全部信号  ›",()=>OpenMarketAlert(null));
                all.Foreground=B(Blue); all.FontSize=13+offset; all.Padding=new Thickness(5,3,5,3);
                all.Name="OpenMarketSignals";
                Right(foot,all);
                string hint=visibleSignals.All(x=>x.Options.Click==leader.Click)?
                    "点击股票"+noticeClicks[leader.Click]:"悬停查看点击操作";
                if (popupSeconds<0) hint="手动关闭  ·  "+hint;
                var help=Txt(hint,12+offset,Muted);
                help.TextTrimming=TextTrimming.CharacterEllipsis;
                foot.Children.Add(help);
            }
            box.Add(foot);
            marketToast.Width=Math.Min(w,SystemParameters.WorkArea.Width);
            marketToast.Height=106+rowHeight*visibleSignals.Length;
            PositionMarketPopup();
        }
        UIElement PopupRow(NoticeItem item,int rowHeight,int offset)
        {
            var hit=item.Hit;
            var n=item.Options;
            var dock=new DockPanel();
            var text=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            var head=new DockPanel();
            Right(head,Txt(hit.Price>0?Number(hit.Price):"—",17+offset,Ink,true));
            var code=Txt(previewing?"示例":hit.Code.ToUpperInvariant(),12+offset,Muted);
            var name=Txt(hit.Name,16+offset,Ink,true);
            name.TextTrimming=TextTrimming.CharacterEllipsis;
            var line=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};
            Right(line,Spaced(code,8,4));
            line.Children.Add(name);
            head.Children.Add(line);
            text.Children.Add(head);
            var detail=new DockPanel { Margin=new Thickness(0,3,0,0) };
            Right(detail,Spaced(Txt(TimePart(hit.Time),12+offset,Muted),6));
            if (item.Titles.Length>1) Right(detail,Spaced(Txt("+"+(item.Titles.Length-1),12+offset,Blue,true),4));
            var rule=Txt(hit.Rule,13+offset,n.Level==2?Red:n.Level==1?"#A35C06":Blue);
            rule.TextTrimming=TextTrimming.CharacterEllipsis;
            detail.Children.Add(rule);
            text.Children.Add(detail);
            if (!previewing)
            {
                var button=ActionButton(n.Click==1?"看 K 线":"复制代码",()=>{},"Light");
                button.Padding=new Thickness(4,2,4,2);
                button.Width=72+offset*5; button.Height=32+offset;
                button.FontSize=13+offset;
                button.ToolTip=n.Click==1?"打开 K 线":"复制六位股票代码";
                Action copy=delegate {
                    try { Clipboard.SetText(hit.Code.Substring(2)); if(n.Click==1) code.Text="已复制"; else button.Content="已复制"; }
                    catch (System.Runtime.InteropServices.ExternalException) { if(n.Click==1) code.Text="请重试"; else button.Content="重试复制"; }
                };
                button.Click+=delegate {if(n.Click==1)OpenMarketAlert(hit);else copy();};
                Right(dock,Spaced(button,10));
                var open=ActionButton(text,delegate {
                    if (n.Click==1) copy();
                    else OpenMarketAlert(n.Click==3?null:hit,n.Click==2);
                });
                open.Padding=new Thickness(0);
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                open.ToolTip=string.Join("、",item.Titles)+"  "+hit.Detail+"\n点击"+noticeClicks[n.Click];
                dock.Children.Add(open);
            }
            else dock.Children.Add(text);
            return new Border { Height=rowHeight, BorderThickness=new Thickness(0,0,0,1), BorderBrush=B(Line), Child=dock };
        }
        void OpenMarketAlert(MarketEvent hit,bool add=false)
        {
            if (marketToast!=null) marketToast.Close();
            if (!Real || closed || scanner==null) return;
            if (Window.WindowState==WindowState.Minimized) Window.WindowState=WindowState.Normal;
            if (prefs.Custom) Window.Activate(); else RestoreDesktop();
            if (Find<Grid>("AddDialog").IsVisible) HideAdd();
            CloseOverlay();
            if (hit==null) {Navigate(2,true);return;}
            var row=new MarketRow { Code=hit.Code, Name=hit.Name, At=hit.Time, Detail=hit.Rule+"  "+hit.Detail };
            if (add) Track(row,true); else ShowCandles(row);
        }
    }
}
