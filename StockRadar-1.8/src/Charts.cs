using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal static class Plot
    {
        internal static Color Up = Color.FromRgb(230, 75, 85);
        internal static Color Down = Color.FromRgb(9, 155, 115);
        internal static readonly Color Flat = Color.FromRgb(106, 120, 142);
        internal static readonly Brush Axis = new SolidColorBrush(Color.FromRgb(111, 125, 146));
        internal static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(51, 66, 89));
        internal static readonly Pen Grid = Dashed(223, 229, 238, 3, 3);
        internal static readonly Pen Reference = Dashed(155, 169, 189, 5, 3);
        internal static readonly Pen Guide = Dashed(100, 116, 139, 3, 2);
        private static readonly Typeface Font = new Typeface("Microsoft YaHei UI");

        private static Pen Dashed(byte r, byte g, byte b, double dash, double gap)
        {
            Pen pen = new Pen(new SolidColorBrush(Color.FromRgb(r, g, b)), 1);
            pen.DashStyle = new DashStyle(new double[] { dash, gap }, 0);
            pen.DashCap = PenLineCap.Flat;
            pen.Freeze();
            return pen;
        }

        internal static FormattedText Text(Visual owner, string text, Brush brush, double size)
        {
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                Font, size, brush, VisualTreeHelper.GetDpi(owner).PixelsPerDip);
        }

        internal static string Price(double value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        // Include the reference price in the detail plot only. Small multiples
        // use their full height to show fine changes within each series.
        internal static void Range(double[] data, double reference, out double low, out double high)
        {
            low = high = reference > 0 ? reference : data[0];
            foreach (double value in data)
            {
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
            double padding = Math.Max((high - low) * 0.09, (0.06 - high + low) / 2);
            low -= padding;
            high += padding;
        }

        internal static Point[] Map(double[] data, Rect area, double low, double high)
        {
            Point[] path = new Point[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                double x = data.Length == 1 ? area.Right : area.Left + area.Width * i / (data.Length - 1);
                path[i] = new Point(x, area.Top + area.Height * (high - data[i]) / (high - low));
            }
            return path;
        }

        internal static Color Trend(double latest, double reference)
        {
            return latest > reference ? Up : latest < reference ? Down : Flat;
        }

        internal static void Series(DrawingContext dc, Point[] path, double bottom, Color color, bool small)
        {
            Brush ink = new SolidColorBrush(color);
            Point last = path[path.Length - 1];
            if (path.Length > 1)
            {
                StreamGeometry line = new StreamGeometry();
                using (StreamGeometryContext pen = line.Open())
                {
                    pen.BeginFigure(path[0], true, false);
                    for (int i = 1; i < path.Length; i++)
                        pen.LineTo(path[i], true, false);
                    pen.LineTo(new Point(last.X, bottom), false, false);
                    pen.LineTo(new Point(path[0].X, bottom), false, false);
                }
                line.Freeze();
                LinearGradientBrush wash = new LinearGradientBrush(
                    Color.FromArgb((byte)(small ? 39 : 52), color.R, color.G, color.B),
                    Color.FromArgb(1, color.R, color.G, color.B), 90);
                Pen stroke = new Pen(ink, small ? 1.35 : 1.8);
                stroke.LineJoin = PenLineJoin.Round;
                stroke.StartLineCap = stroke.EndLineCap = PenLineCap.Round;
                dc.DrawGeometry(wash, stroke, line);
            }
            if (!small)
            {
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(38, color.R, color.G, color.B)), null, last, 6, 6);
                dc.DrawEllipse(ink, new Pen(Brushes.White, 1), last, 3.4, 3.4);
            }
            else if (path.Length == 1)
                dc.DrawEllipse(ink, null, last, 1.5, 1.5);
        }
    }

    public class Sparkline : FrameworkElement
    {
        internal Color? Tone;
        private double[] data;
        private double reference;

        public void Update(List<double> points, double previousClose)
        {
            data = points == null ? null : points.ToArray();
            reference = previousClose;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (data == null || data.Length == 0 || ActualWidth < 5 || ActualHeight < 5) return;
            Rect area = new Rect(2, 2, ActualWidth - 4, ActualHeight - 4);
            double low, high;
            Plot.Range(data, 0, out low, out high);
            Plot.Series(dc, Plot.Map(data, area, low, high), area.Bottom,
                Tone??Plot.Trend(data[data.Length - 1], reference), true);
        }
    }

    public partial class PriceChart : FrameworkElement
    {
        private const int SecondsPerPoint = 2;
        private double[] data;
        private double reference;
        private Point? cursor;
        private DateTime[] times;

        public void UpdateLive(List<TimedPrice> samples, double previousClose)
        {
            var filtered = new List<TimedPrice>(samples);
            // 收盘后的重复快照保留在详情中，不拉长分时线。
            while (filtered.Count > 1)
            {
                var end = filtered[filtered.Count - 1];
                if (end.Time.TimeOfDay.TotalMinutes <= 900 || end.Price != filtered[filtered.Count-2].Price) break;
                filtered.RemoveAt(filtered.Count - 1);
            }
            times = filtered.ConvertAll(p=>p.Time).ToArray();
            data = filtered.ConvertAll(p=>p.Price).ToArray();
            reference = previousClose;
            InvalidateVisual();
        }

        public void Update(List<double> points, double previousClose)
        {
            times = null;
            data = points == null ? null : points.ToArray();
            reference = previousClose;
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            cursor = e.GetPosition(this);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            cursor = null;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 5 || h < 5) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (Terminal) { DrawSession(dc,w,h); return; }
            if (times != null && times.Length <= 1)
            {
                var note = Plot.Text(this,"等待更多分时数据",Plot.Axis,13);
                dc.DrawText(note,new Point((w-note.Width)/2,(h-note.Height)/2));
                return;
            }
            if (data == null || data.Length == 0) return;
            bool compact = w < 150 || h < 82;
            double low, high;
            Plot.Range(data, reference, out low, out high);
            double gutter = Plot.Text(this, Plot.Price(high), Plot.Axis, 11).Width + 14;
            Rect area = compact ? new Rect(2, 2, w - 4, h - 4)
                                : new Rect(2, 10, w - gutter - 2, h - 36);
            Color color = Plot.Trend(data[data.Length - 1], reference);
            Point[] path = Plot.Map(data, area, low, high);
            if (times != null)
            {
                double first = TradingSeconds(times[0]);
                double duration = TradingSeconds(times[times.Length-1]) - first;
                if (duration > 0)
                    for (int i = 0; i < path.Length; i++)
                        path[i].X = area.Left + (TradingSeconds(times[i]) - first) * area.Width / duration;
            }
            if (!compact)
            {
                if (times == null) DrawTimeScale(dc, area);
                else DrawQuoteTimes(dc,area,path);
                DrawPriceScale(dc, area, low, high);
            }
            Plot.Series(dc, path, area.Bottom, color, compact);
            if (!compact && cursor.HasValue && area.Contains(cursor.Value))
            {
                int index = 0;
                for (int i=1; i<path.Length; i++)
                    if (Math.Abs(path[i].X-cursor.Value.X) <= Math.Abs(path[index].X-cursor.Value.X)) index=i;
                DrawCursor(dc, area, path[index], index, color);
            }
        }

        private static double TradingSeconds(DateTime time)
        {
            double sec = time.TimeOfDay.TotalSeconds;
            return sec - Math.Min(90*60,Math.Max(0,sec-690*60));
        }
        private void DrawQuoteTimes(DrawingContext dc,Rect area,Point[] path)
        {
            double y=area.Bottom+7;
            int last=times.Length-1;
            dc.DrawText(Plot.Text(this,times[0].ToString("HH:mm"),Plot.Axis,11),new Point(area.Left,y));
            var end=Plot.Text(this,times[last].ToString("HH:mm"),Plot.Axis,11);
            dc.DrawText(end,new Point(area.Right-end.Width,y));
            double next=area.Left+54;
            for(int i=1;i<last;i++)
            {
                double x=path[i].X;
                if(x<next || x>area.Right-54 || times[i].Minute%30!=0) continue;
                dc.DrawLine(Plot.Grid,new Point(x,area.Top),new Point(x,area.Bottom));
                var label=Plot.Text(this,times[i].ToString("HH:mm"),Plot.Axis,11);
                dc.DrawText(label,new Point(x-label.Width/2,y));
                next=x+52;
            }
        }

        private void DrawPriceScale(DrawingContext dc, Rect area, double low, double high)
        {
            double refY = area.Top + area.Height * (high - reference) / (high - low);
            int steps = Math.Max(1, Math.Min(4, (int)(area.Height / 28)));
            bool caption = reference > 0 && area.Height >= 95;
            double labelY = refY + (refY < area.Top + 15 ? 14 : -14);
            for (int j = 0; j <= steps; j++)
            {
                double y = area.Top + area.Height * j / steps;
                if (reference > 0 && Math.Abs(refY - y) < 17) continue;
                if (caption && Math.Abs(labelY - y) < 15) continue;
                PriceLevel(dc, area, y, high - (high - low) * j / steps, Plot.Grid, Plot.Axis);
            }
            if (reference <= 0) return;
            PriceLevel(dc, area, refY, reference, Plot.Reference, Plot.Ink);
            if (!caption) return;
            FormattedText label = Plot.Text(this, "昨收", Plot.Axis, 10.5);
            dc.DrawText(label, new Point(ActualWidth - label.Width - 1, labelY - label.Height / 2));
        }

        private void PriceLevel(DrawingContext dc, Rect area, double y, double value, Pen line, Brush textBrush)
        {
            dc.DrawLine(line, new Point(area.Left, y), new Point(area.Right, y));
            FormattedText label = Plot.Text(this, Plot.Price(value), textBrush, 11);
            dc.DrawText(label, new Point(ActualWidth - label.Width - 1, y - label.Height / 2));
        }

        private static string Age(int seconds)
        {
            if (seconds == 0) return "现在";
            if (seconds % 60 == 0) return (seconds / 60).ToString() + "分钟前";
            return seconds.ToString() + "秒前";
        }

        private void DrawTimeScale(DrawingContext dc, Rect area)
        {
            double y = area.Bottom + 7;
            FormattedText end = Plot.Text(this, "现在", Plot.Axis, 11);
            dc.DrawText(end, new Point(area.Right - end.Width, y));
            if (data.Length == 1) return;
            dc.DrawText(Plot.Text(this, "较早", Plot.Axis, 11), new Point(area.Left, y));
            int duration = (data.Length - 1) * SecondsPerPoint;
            foreach (int step in new int[] { 10, 15, 30, 60, 90, 120, 180, 240 })
            {
                double spacing = area.Width * step / duration;
                if (spacing < 58) continue;
                for (int age = step; age < duration; age += step)
                {
                    double x = area.Right - spacing * age / step;
                    if (x - area.Left < 55) break;
                    dc.DrawLine(Plot.Grid, new Point(x, area.Top), new Point(x, area.Bottom));
                    string elapsed = step < 60 ? age.ToString() + "秒前" : Age(age);
                    FormattedText tick = Plot.Text(this, elapsed, Plot.Axis, 11);
                    dc.DrawText(tick, new Point(x - tick.Width / 2, y));
                }
                break;
            }
        }

        private void DrawCursor(DrawingContext dc, Rect area, Point p, int index, Color color)
        {
            dc.DrawLine(Plot.Guide, new Point(p.X, area.Top), new Point(p.X, area.Bottom));
            dc.DrawLine(Plot.Guide, new Point(area.Left, p.Y), new Point(area.Right, p.Y));
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.5), p, 4, 4);
            string age = times == null ? Age((data.Length - 1 - index) * SecondsPerPoint) : times[index].ToString("HH:mm:ss");
            FormattedText tip = Plot.Text(this, age + "   " + Plot.Price(data[index]), Brushes.White, 11.5);
            double w = tip.Width + 18, h = tip.Height + 9;
            double x = p.X + 12 + w < area.Right ? p.X + 12 : p.X - 12 - w;
            double y = p.Y - h - 10 >= area.Top ? p.Y - h - 10 : p.Y + 10;
            x = Math.Max(area.Left, Math.Min(x, ActualWidth - w));
            y = Math.Min(y, area.Bottom - h);
            dc.DrawRoundedRectangle(Plot.Ink, null, new Rect(x, y, w, h), 5, 5);
            dc.DrawText(tip, new Point(x + 9, y + 4));
        }
    }
}
