using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal sealed class CandlePlot : FrameworkElement
    {
        internal bool Night;
        internal Brush NightUp,NightDown;
        static readonly Brush PaperInk=Paint(36,53,78),PaperMuted=Paint(98,117,143);
        static readonly Brush DimInk=Paint(224,233,247),DimMuted=Paint(155,176,200);
        Brush Ink {get{return Night?DimInk:PaperInk;}}
        Brush Muted {get{return Night?DimMuted:PaperMuted;}}
        Brush Rise {get{return Night && NightUp!=null?NightUp:Up;}}
        Brush Fall {get{return Night && NightDown!=null?NightDown:Down;}}
        internal static Brush Up = Paint(222, 60, 73), Down = Paint(4, 143, 104);
        static readonly Brush[] DarkLines={ Paint(252,191,86),Paint(91,180,255),Paint(212,148,248) };
        Brush[] Lines { get { return Night?DarkLines:LightLines; } }
        static readonly Brush[] LightLines = { Paint(204, 127, 12), Paint(37, 99, 225), Paint(144, 65, 186) };
        static readonly int[] Periods = { 5, 10, 20 };
        static readonly Typeface Face = new Typeface("Microsoft YaHei UI");
        static readonly Pen PaperGrid=new Pen(Paint(226,233,242),1),NightGrid=new Pen(Paint(40,57,79),1);
        Pen Grid { get { return Night?NightGrid:PaperGrid; } }
        static readonly Pen Guide = new Pen(Paint(96, 116, 143), 1) { DashStyle = DashStyles.Dash };
        MarketBar[] bars = new MarketBar[0];
        readonly double[][] means = new double[3][];
        int span = 80, start, dragStart;
        double dragX;
        Point? cursor;
        internal int inspected=-1;
        internal void CopyRange(CandlePlot original)
        {
            if(original==null || original.bars.Length!=bars.Length)return;
            span=original.span;
            start=Clamp(original.start);
            inspected=original.inspected;
            InvalidateVisual();
        }
        internal bool Inspect(Key key)
        {
            if(Count==0 || (key!=Key.Left && key!=Key.Right && key!=Key.Home && key!=Key.End))return false;
            int index=inspected<0?start+Count-1:inspected;
            if(cursor.HasValue && field.Width>0 && field.Contains(cursor.Value))
                index=start+Math.Min(Count-1,(int)((cursor.Value.X-field.Left)*Count/field.Width));
            if(key==Key.Home)index=0;
            else if(key==Key.End)index=bars.Length-1;
            else index+=key==Key.Left?-1:1;
            cursor=null;
            inspected=Math.Min(bars.Length-1,Math.Max(0,index));
            if(inspected<start)start=inspected;
            if(inspected>=start+Count)start=Clamp(inspected-Count+1);
            InvalidateVisual();
            return true;
        }
        Rect field;

        static Brush Paint(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red,green,blue));
            brush.Freeze();
            return brush;
        }

        public void Set(MarketBar[] data)
        {
            bars = (data ?? new MarketBar[0]).Where(x => x != null && x.Low > 0 && x.High >= x.Low &&
                x.Open > 0 && x.Close > 0 && !double.IsInfinity(x.High)).ToArray();
            span = 80;
            inspected=-1;
            start = Math.Max(0, bars.Length - span);
            cursor = null;
            for (int j = 0; j < Periods.Length; j++)
            {
                int n = Periods[j];
                means[j] = new double[bars.Length];
                double sum = 0;
                for (int i = 0; i < bars.Length; i++)
                {
                    sum += bars[i].Close;
                    if (i >= n) sum -= bars[i-n].Close;
                    means[j][i] = i+1 >= n ? sum/n : double.NaN;
                }
            }
            InvalidateVisual();
        }

        int Count { get { return Math.Min(span,bars.Length); } }
        int Clamp(int left) { return Math.Max(0, Math.Min(bars.Length-Count, left)); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Count == 0 || field.Width <= 0) return;
            Point p = e.GetPosition(this);
            double fraction = Math.Max(0,Math.Min(1,(p.X-field.Left)/field.Width));
            double index = start + fraction*Count;
            span = Math.Max(12,Math.Min(Math.Min(360,bars.Length), (int)Math.Round(Count*(e.Delta>0 ? 0.8 : 1.25))));
            start = Clamp((int)Math.Round(index - fraction*Count));
            inspected=-1;
            cursor = p;
            InvalidateVisual();
            e.Handled = true;
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (Count == 0 || !field.Contains(e.GetPosition(this))) return;
            dragX = e.GetPosition(this).X;
            dragStart = start;
            CaptureMouse();
            e.Handled = true;
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);
            if (IsMouseCaptured && field.Width > 0)
                start = Clamp(dragStart + (int)Math.Round((dragX - p.X)*Count/field.Width));
            inspected=-1;
            cursor = field.Contains(p) ? (Point?)p : null;
            InvalidateVisual();
        }
        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            cursor = null;
            InvalidateVisual();
        }
        double Label(DrawingContext dc, string value, double x, double y, Brush brush, double align = 0)
        {
            var text = new FormattedText(value ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Face,12,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            x = Math.Max(0,Math.Min(ActualWidth-text.Width,x-align*text.Width));
            dc.DrawText(text,new Point(x,y));
            return x + text.Width;
        }
        static string FormatVolume(double v)
        {
            return v >= 1e8 ? (v/1e8).ToString("0.##")+"亿" : v >= 1e4 ? (v/1e4).ToString("0.##")+"万" : v.ToString("0.##");
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            field = Rect.Empty;
            if (w < 100 || h < 80) return;
            dc.DrawRectangle(Night?Brushes.Transparent:Brushes.White,null,new Rect(0,0,w,h));
            if (Count == 0 || w < 310 || h < 160)
            {
                Label(dc,Count == 0 ? "暂无 K 线数据" : "请放大窗口查看",w/2,h/2-8,Muted,.5);
                return;
            }
            int end = start+Count;
            bool wrap=w<705;
            double top = wrap ? 65 : 50;
            field = new Rect(4,top,w-78,h-top-26);
            double floor = field.Top + field.Height*.72;
            double volHeight = field.Bottom-floor-12;
            double step = field.Width/Count;
            double body = Math.Max(1,step*.68);
            double low = double.MaxValue, high = 0, volume = 1;
            for (int i = start; i < end; i++)
            {
                low = Math.Min(low,bars[i].Low); high = Math.Max(high,bars[i].High);
                volume = Math.Max(volume,bars[i].Volume);
                foreach (var series in means)
                    if (!double.IsNaN(series[i])) { low = Math.Min(low,series[i]); high = Math.Max(high,series[i]); }
            }
            double pad = Math.Max(.02,(high-low)*.05);
            high += pad; low = Math.Max(0,low-pad);
            Func<int,double> X = i => field.Left + (i-start+.5)*step;
            Func<double,double> Y = v => field.Top + (high-v)/(high-low)*(floor-field.Top);
            int active = inspected>=0 ? inspected : cursor.HasValue ? Math.Min(end-1,Math.Max(start,start+(int)((cursor.Value.X-field.Left)/step))) : end-1;
            MarketBar bar = bars[active];
            Brush tone = bar.Close >= bar.Open ? Rise : Fall;
            double dx = Label(dc,bar.Time,4,0,Ink) + 18;
            double dy = 0;
            if (wrap) { dx = 4; dy = 20; }
            dx = Label(dc,string.Format("开 {0:F2}    高 {1:F2}    低 {2:F2}    收 {3:F2}", bar.Open,bar.High,bar.Low,bar.Close), dx,dy,tone)+20;
            Label(dc,"成交量 "+FormatVolume(bar.Volume)+"股",wrap ? w-4 : dx,0,Ink,wrap ? 1 : 0);
            dx = 4;
            for (int j = 0; j < Periods.Length; j++)
            {
                double avg = means[j][active];
                dx = Label(dc,"MA"+Periods[j]+"  "+(double.IsNaN(avg) ? "—" : avg.ToString("F2")),dx,dy+21,Lines[j])+18;
            }
            int intervals = Math.Max(1, Math.Min(4,(int)((floor-field.Top)/30)));
            for (int i = 0; i <= intervals; i++)
            {
                double v = high - i*(high-low)/intervals;
                double y = Y(v);
                dc.DrawLine(Grid,new Point(field.Left,y),new Point(field.Right,y));
                Label(dc,v.ToString("F2"),w-3,y-8,Muted,1);
            }
            dc.DrawLine(Grid,field.BottomLeft,field.BottomRight);
            Label(dc,"量",w-3,field.Bottom-volHeight,Muted,1);
            int labels = Math.Max(1,Math.Min(Count-1,Math.Min(5, (int)(field.Width/143))));
            for (int i = 0; i <= labels; i++)
            {
                if (Count == 1 && i == 1) break;
                int idx = start+(int)Math.Round((Count-1)*i/(double)labels);
                double x = X(idx);
                dc.DrawLine(Grid,new Point(x,field.Top),new Point(x,field.Bottom));
                var stamp = bars[idx].Time ?? "";
                if (stamp.Length >= 16 && stamp[4] == '-') stamp = stamp.Substring(5,11);
                Label(dc,stamp,x,field.Bottom+4,Muted,i == 0 ? 0 : i == labels ? 1 : .5);
            }
            for (int i = start; i < end; i++)
            {
                var b = bars[i];
                Brush color = b.Close >= b.Open ? Rise : Fall;
                double x = X(i), height = Math.Max(1,volHeight*b.Volume/volume);
                dc.DrawLine(new Pen(color,1),new Point(x,Y(b.Low)),new Point(x,Y(b.High)));
                dc.DrawRectangle(color,null,new Rect(x-body*.5,Y(Math.Max(b.Open,b.Close)),body,Math.Max(1,Math.Abs(Y(b.Open)-Y(b.Close)))));
                if (b.Volume > 0) dc.DrawRectangle(color,null,new Rect(x-body*.5,field.Bottom-height,body,height));
            }
            for (int j = 0; j < Periods.Length; j++)
            {
                var pen = new Pen(Lines[j],1.35);
                for (int i = Math.Max(start+1,Periods[j]); i < end; i++)
                    dc.DrawLine(pen,new Point(X(i-1),Y(means[j][i-1])),new Point(X(i),Y(means[j][i])));
            }
            if (inspected>=0 || (cursor.HasValue && field.Contains(cursor.Value)))
            {
                double x = X(active), y = inspected>=0?Y(bar.Close):cursor.Value.Y;
                dc.DrawLine(Guide,new Point(x,field.Top),new Point(x,field.Bottom));
                dc.DrawLine(Guide,new Point(field.Left,y),new Point(field.Right,y));
                if (y <= floor)
                {
                    double v = high - (y-field.Top)*(high-low)/(floor-field.Top);
                    dc.DrawRoundedRectangle(PaperInk,null,new Rect(field.Right+3,y-10,68,20),3,3);
                    Label(dc,v.ToString("F2"),w-6,y-8,Brushes.White,1);
                }
            }
        }
    }
}
