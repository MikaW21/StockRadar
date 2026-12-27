using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace StockRadar
{
    public partial class PriceChart
    {
        internal bool Terminal, Night, MiniPanel;
        internal Brush MiniTone;
        Brush positive=Brushes.Crimson,negative=Brushes.SeaGreen;
        internal void SetColors(string up,string down)
        {
            positive=SessionInk(up);
            negative=SessionInk(down);
            InvalidateVisual();
        }
        static readonly System.Collections.Generic.Dictionary<string,Brush> colors=new System.Collections.Generic.Dictionary<string,Brush>();
        static Brush SessionInk(string code)
        {
            Brush c;
            if(!colors.TryGetValue(code,out c))
            {
                c=(Brush)new BrushConverter().ConvertFromString(code);
                c.Freeze();colors.Add(code,c);
            }
            return c;
        }
        internal static double SessionFraction(DateTime stamp)
        {
            double m=stamp.TimeOfDay.TotalMinutes;
            // Freeze the lunch break on one x position. Auction and post-close
            // snapshots may be stamped outside the continuous trading sessions.
            return Math.Max(0,Math.Min(240,m-570-Math.Max(0,Math.Min(90,m-690))))/240;
        }
        void TickLabel(DrawingContext dc,string text,Brush ink,double size,double x,double y,double align)
        {
            var ft=Plot.Text(this,text,ink,size);
            dc.DrawText(ft,new Point(Math.Max(0,Math.Min(x-align*ft.Width,ActualWidth-ft.Width)),
                Math.Max(0,Math.Min(y-ft.Height/2,ActualHeight-ft.Height))));
        }
        void DrawSession(DrawingContext dc,double w,double h)
        {
            var muted=SessionInk(Night?"#94A9C3":"#637793");
            var grid=new Pen(SessionInk(Night?"#26384F":"#E2EAF3"),1);
            var dash=new Pen(SessionInk(Night?"#7C94B3":"#94A6BF"),1){DashStyle=new DashStyle(new double[]{4,4},0)};
            if(data==null || data.Length<2 || reference<=0)
            {
                TickLabel(dc,"等待更多分时数据",muted,12,w*.5,h*.5,.5);
                return;
            }
            double extreme=0;
            for(int i=0;i<data.Length;i++) extreme=Math.Max(extreme,Math.Abs(data[i]-reference));
            bool mini=MiniPanel || w<355 || h<122;
            int intervals=mini?1:h>310?4:h>209?3:2;
            double unit=Math.Max(.01,Math.Ceiling((extreme*1.095/intervals)*100)/100.0);
            double extent=intervals*unit;
            double low=reference-extent,high=reference+extent;
            double left=mini?3:Plot.Text(this,Plot.Price(high),muted,12).Width+12;
            double right=mini?4:Plot.Text(this,"+"+(extent/reference).ToString("P2",CultureInfo.InvariantCulture).Replace(" ",""),muted,12).Width+10;
            bool ticks=h>=87;
            double top=mini?7:13,foot=ticks?(mini?22:29):6;
            if(w<=left+right+8 || h<=top+foot+8)return;
            var area=new Rect(left,top,w-left-right,h-top-foot);
            Point[] points=Plot.Map(data,area,low,high);
            if(times!=null)
                for(int i=0;i<points.Length;i++) points[i].X=area.Left+SessionFraction(times[i])*area.Width;
            for(int i=-intervals;i<=intervals;i++)
            {
                double y=area.Top+area.Height*(intervals-i)/(2*intervals);
                double price=reference+unit*i;
                var ink=i==0?muted:i>0?positive:negative;
                dc.DrawLine(i==0?dash:grid,new Point(area.Left,y),new Point(area.Right,y));
                if(mini)continue;
                TickLabel(dc,Plot.Price(price),ink,11.5,area.Left-9,y,1);
                TickLabel(dc,(i*unit/reference*100).ToString("+0.00;-0.00;0.00",CultureInfo.InvariantCulture)+"%",ink,11.5,area.Right+9,y,0);
            }
            if(ticks && times!=null)
            {
                var tags=new[]{"09:30","10:30","11:30 / 13:00","14:00","15:00"};
                for(int i=0;i<=4;i++)
                {
                    double x=area.Left+area.Width*i/4;
                    if(i>0 && i<4)dc.DrawLine(grid,new Point(x,area.Top),new Point(x,area.Bottom));
                    if((mini || area.Width<397) && (i==1 || i==3))continue;
                    if(mini && area.Width<193 && i==2)continue;
                    TickLabel(dc,i==2 && mini?"11:30":tags[i],muted,mini?10:11,x,area.Bottom+(mini?12:16),i==0?0:i==4?1:.5);
                }
            }
            else if(ticks)
            {
                int div=mini?2:Math.Max(2,Math.Min(6,(int)(area.Width/75)));
                for(int i=0;i<=div;i++)
                {
                    double x=area.Left+area.Width*i/div;
                    if(i>0 && i<div)dc.DrawLine(grid,new Point(x,area.Top),new Point(x,area.Bottom));
                    TickLabel(dc,Age((int)Math.Round((data.Length-1)*(div-i)/(double)div)*SecondsPerPoint),
                        muted,mini?10:11,x,area.Bottom+(mini?12:16),i==0?0:i==div?1:.5);
                }
            }
            var priceInk=MiniTone??(data[data.Length-1]==reference?muted:data[data.Length-1]>reference?positive:negative);
            var color=((SolidColorBrush)(mini?priceInk:SessionInk(Night?"#6BB8FF":"#256CE0"))).Color;
            Plot.Series(dc,points,area.Bottom,color,mini);
            if(cursor.HasValue && area.Contains(cursor.Value))
            {
                int index=0;
                for(int i=1;i<points.Length;i++)
                    if(Math.Abs(points[i].X-cursor.Value.X)<=Math.Abs(points[index].X-cursor.Value.X))index=i;
                var p=points[index];
                dc.DrawLine(dash,new Point(p.X,area.Top),new Point(p.X,area.Bottom));
                dc.DrawLine(dash,new Point(area.Left,p.Y),new Point(area.Right,p.Y));
                dc.DrawEllipse(new SolidColorBrush(color),new Pen(Brushes.White,1.4),p,3.5,3.5);
                string time=times==null?Age((data.Length-1-index)*SecondsPerPoint):times[index].ToString(mini?"HH:mm":"HH:mm:ss");
                string change=((data[index]/reference-1)*100).ToString("+0.00;-0.00;0.00",CultureInfo.InvariantCulture)+"%";
                string hint=time+"   "+Plot.Price(data[index])+"   "+change;
                var text=Plot.Text(this,hint,Brushes.White,mini?10.5:12);
                var tw=text.Width+16; var th=text.Height+10;
                double tx=p.X+12+tw>area.Right?p.X-12-tw:p.X+12;
                var box=new Rect(Math.Max(0,Math.Min(w-tw,tx)),Math.Max(0,Math.Min(h-th,p.Y<area.Top+th+9?p.Y+8:p.Y-th-8)),tw,th);
                dc.DrawRoundedRectangle(SessionInk("#243B5C"),null,box,5,5);
                dc.DrawText(text,new Point(box.Left+8,box.Top+4));
            }
        }
    }
}
