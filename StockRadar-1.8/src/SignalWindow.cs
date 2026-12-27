using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        internal Window signalWindow;

        internal void CloseSignalWindow()
        {
            if (signalWindow!=null) signalWindow.Close();
        }

        internal void ToggleSignalWindow()
        {
            if (signalWindow!=null) { CloseSignalWindow(); return; }
            if (closed || !Real || scanner==null) return;

            var box=new StackPanel();
            var w=Tool("StockRadar · 信号小窗",388,160,box);
            signalWindow=w;
            var work=SystemParameters.WorkArea;
            w.Left=work.Left+12;
            w.Top=work.Top+18;

            var header=new DockPanel {Height=32};
            header.Children.Add(CloseButton(w));
            var history=ActionButton("全部记录  ›",()=>OpenMarketAlert(null));
            history.Name="SignalHistory";
            history.Foreground=B(Blue);
            history.FontSize=13;
            history.Padding=new Thickness(7,3,7,3);
            Right(header,Spaced(history,4,8));
            var count=Txt("",12,Blue,true);
            var chip=new Border{Child=count,Background=B(Pale),CornerRadius=new CornerRadius(5),
                Padding=new Thickness(7,2,7,2),VerticalAlignment=VerticalAlignment.Center};
            var handle=new Border { Background=Brushes.Transparent, Cursor=Cursors.SizeAll,
                Child=H(Icon("M2,12 H6 L10,4 L14,20 L18,12 H22",Blue,19),Spaced(Txt("市场信号",15,Ink,true),7,10),chip) };
            handle.MouseLeftButtonDown+=(o,e)=>{
                if (e.LeftButton!=MouseButtonState.Pressed) return;
                w.DragMove();
                PositionMarketPopup();
            };
            header.Children.Add(handle);
            box.Children.Add(header);

            var session=Txt("",12,Muted);
            session.TextTrimming=TextTrimming.CharacterEllipsis;
            var latest=Txt("",12,Muted);
            var status=new DockPanel{Height=29};
            Right(status,Spaced(latest,6));
            status.Children.Add(session);
            box.Children.Add(status);
            var rows=new StackPanel { Background=Brushes.Transparent };
            box.Children.Add(rows);

            MarketEvent[] shown=null;
            // Read only the existing scanner snapshot. No polling request or notification dequeue.
            Action refresh=delegate {
                if (signalWindow!=w) return;
                if (closed || !Real || scanner==null) { w.Close(); return; }
                var r=report;
                bool stopped=paused || (r!=null && r.Paused);
                bool stale=scanBroken || (r!=null && r.Failures>0);
                count.Text=r==null?"加载中":"今日 "+r.DayEvents.ToString("N0")+" 条";
                session.Text=stopped?"监控已暂停":scanBroken?"扫描未连接":stale?"报价异常，保留旧快照":
                    r==null?"正在加载":string.IsNullOrEmpty(r.Session)?"等待报价":r.Session;
                session.Foreground=B(stopped || stale?"#A35C06":Muted);
                latest.Text=r==null || string.IsNullOrEmpty(r.Latest)?"暂无报价":"报价  "+DatePart(r.Latest);

                // A signal must not move under a user's pointer during a copy.
                if (shown!=null && rows.IsMouseOver) return;
                var signals=r==null || r.Events==null ? new MarketEvent[0] :
                    r.Events.Where(ev=>ev!=null).Take(4).ToArray();
                if (shown!=null && signals.Length==shown.Length &&
                    signals.Zip(shown,(x,y)=>x.Code==y.Code && x.Name==y.Name && x.Time==y.Time &&
                        x.Price==y.Price && x.Rule==y.Rule && x.Detail==y.Detail).All(same=>same)) return;

                shown=signals;
                rows.Children.Clear();
                if (signals.Length==0)
                {
                    var empty=Txt("暂无市场信号",14,Muted);
                    empty.HorizontalAlignment=HorizontalAlignment.Center;
                    rows.Children.Add(SignalBand(empty));
                }
                foreach (var signal in signals) rows.Children.Add(SignalRow(signal));
                w.Height=36+32+29+62*rows.Children.Count;
                if (work.Contains(new Point(w.Left,w.Top)) && w.Top+w.Height>work.Bottom)
                    w.Top=Math.Max(work.Top,work.Bottom-w.Height);
                PositionMarketPopup();
            };
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=delegate {refresh();};
            rows.MouseLeave+=delegate {refresh();};
            w.Closed+=delegate {
                timer.Stop();
                if (signalWindow==w) signalWindow=null;
                PositionMarketPopup();
            };
            refresh();
            w.Show();
            timer.Start();
        }

        static Border SignalBand(UIElement content)
        {
            return new Border{Height=62,BorderThickness=new Thickness(0,1,0,0),BorderBrush=B(Line),Child=content};
        }

        Border SignalRow(MarketEvent hit)
        {
            string symbol;
            bool valid=Tencent.TrySymbol(hit.Code,out symbol);
            string code=valid?symbol.Substring(2):"—";
            var row=new DockPanel();
            var copy=ActionButton("复制代码",delegate{},"Light");
            copy.IsEnabled=valid;
            copy.ToolTip="复制六位代码  "+code;
            copy.Width=72; copy.Height=25; copy.Padding=new Thickness(4,1,4,1);copy.FontSize=12;
            copy.Click+=delegate {
                if (!valid) return;
                try { Clipboard.SetText(code); copy.Content="已复制"; }
                catch (System.Runtime.InteropServices.ExternalException) { copy.Content="重试复制"; }
            };
            copy.MouseLeave+=delegate {copy.Content="复制代码";};
            var ai=AlertAiButton(hit); ai.Height=25;ai.Width=72;ai.FontSize=12;
            ai.Margin=new Thickness(0,0,0,3);
            var actions=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            actions.Children.Add(ai); actions.Children.Add(copy);
            Right(row,Spaced(actions,12));

            var lines=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            var first=new DockPanel();
            Right(first,Spaced(Txt(hit.Price>0?Number(hit.Price):"—",16,Ink,true),8));
            var stock=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};
            Right(stock,Spaced(Txt(code,12,Muted),8));
            var name=Txt(hit.Name,15,Ink,true);
            name.TextTrimming=TextTrimming.CharacterEllipsis;
            stock.Children.Add(name);
            first.Children.Add(stock);
            lines.Children.Add(first);
            var second=new DockPanel{Margin=new Thickness(0,3,0,0)};
            Right(second,Spaced(Txt(DatePart(hit.Time),12,Muted),8));
            var rule=Txt(hit.Rule,13,Blue);
            rule.TextTrimming=TextTrimming.CharacterEllipsis;
            second.Children.Add(rule);
            lines.Children.Add(second);
            lines.ToolTip=hit.Name+"  "+hit.Time+"\n"+hit.Rule+"  "+hit.Detail;
            row.Children.Add(lines);
            return SignalBand(row);
        }
    }
}
