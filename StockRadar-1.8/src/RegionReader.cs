using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace StockRadar
{
    // Local, code-column-only OCR. No files, system OCR service or network requests.
    internal static class RegionReader
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Box { public int Left,Top,Right,Bottom; }

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w,out Box area);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w,int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int attr,out int value,int size);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        static Drawing.Rectangle Bounds(IntPtr window)
        {
            Box r;
            int cloaked;
            if(window==IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window) ||
                !GetWindowRect(window,out r) || r.Right<=r.Left || r.Bottom<=r.Top ||
                DwmGetWindowAttribute(window,14,out cloaked,4)==0 && cloaked!=0)
                throw new InvalidOperationException("请先将绑定的看盘窗口恢复到桌面。");
            return Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }
        static void EnsureClear(IntPtr target,Drawing.Rectangle area)
        {
            if (!Forms.Screen.AllScreens.Any(s=>s.Bounds.Contains(area)))
                throw new InvalidOperationException("请在同一显示器内完整显示代码区域。");
            // Avoid capturing another window or a notification sitting over the selection.
            int count=0;
            for(var other=GetWindow(target,3);other!=IntPtr.Zero;other=GetWindow(other,3))
            {
                if (++count>1024) throw new InvalidOperationException("暂时无法确认区域是否可见。");
                int hidden;
                Box box;
                if(!IsWindowVisible(other) || IsIconic(other) || !GetWindowRect(other,out box) ||
                    box.Right<=area.Left || box.Left>=area.Right || box.Bottom<=area.Top || box.Top>=area.Bottom ||
                    DwmGetWindowAttribute(other,14,out hidden,4)==0 && hidden!=0) continue;
                throw new InvalidOperationException("代码区域被其他窗口遮挡，请移开后再试。");
            }
        }

        internal static string Pick(IntPtr target)
        {
            Drawing.Rectangle initial=Bounds(target);
            var shown=Drawing.Rectangle.Intersect(initial,Forms.SystemInformation.VirtualScreen);
            if(shown.Width<60 || shown.Height<12) throw new InvalidOperationException("请先完整显示看盘窗口。");
            var view=new Canvas {Background=new SolidColorBrush(Color.FromArgb(42,5,25,51)),Cursor=Cursors.Cross};
            var overlay=new Window {
                Title="StockRadar · 框选股票代码", WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize,
                AllowsTransparency=true, Background=Brushes.Transparent, ShowInTaskbar=false,
                Topmost=true, WindowStartupLocation=WindowStartupLocation.Manual, Content=view
            };
            var dpi=VisualTreeHelper.GetDpi(overlay);
            overlay.Left=shown.X/dpi.DpiScaleX; overlay.Top=shown.Y/dpi.DpiScaleY;
            overlay.Width=shown.Width/dpi.DpiScaleX; overlay.Height=shown.Height/dpi.DpiScaleY;
            var hint=new Border{ Background=new SolidColorBrush(Color.FromRgb(26,53,93)),
                CornerRadius=new CornerRadius(6), Padding=new Thickness(13,8,13,8), IsHitTestVisible=false,
                Child=new TextBlock{ Text="拖动框选六位股票代码列  ·  按 Esc 取消", FontSize=14,
                    Foreground=Brushes.White, FontFamily=new FontFamily("Microsoft YaHei UI") } };
            Canvas.SetLeft(hint,Math.Max(4,(overlay.Width-288)/2));Canvas.SetTop(hint,9);view.Children.Add(hint);
            var frame=new Border{BorderBrush=new SolidColorBrush(Color.FromRgb(16,142,255)),BorderThickness=new Thickness(2),
                Background=new SolidColorBrush(Color.FromArgb(38,58,158,255)), IsHitTestVisible=false};
            view.Children.Add(frame);
            bool dragging=false;
            Point start=new Point();
            string result="";
            overlay.PreviewKeyDown+=(s,e)=>{ if(e.Key==Key.Escape){ e.Handled=true;overlay.Close(); } };
            overlay.MouseRightButtonDown+=(s,e)=>overlay.Close();
            view.MouseLeftButtonDown+=(s,e)=>{
                start=e.GetPosition(view);dragging=view.CaptureMouse();
                hint.Visibility=Visibility.Hidden;
            };
            view.MouseMove+=(s,e)=>{
                var p=e.GetPosition(view);
                if(!dragging)
                {
                    Canvas.SetTop(hint,p.Y<65?Math.Max(8,view.ActualHeight-50):9);
                    return;
                }
                Canvas.SetLeft(frame,Math.Min(start.X,p.X));Canvas.SetTop(frame,Math.Min(start.Y,p.Y));
                frame.Width=Math.Abs(start.X-p.X);frame.Height=Math.Abs(start.Y-p.Y);
            };
            var chosen=Drawing.Rectangle.Empty;
            view.MouseLeftButtonUp+=(s,e)=>{
                if(!dragging)return;
                dragging=false;
                var a=view.PointToScreen(start);var b=view.PointToScreen(e.GetPosition(view));
                view.ReleaseMouseCapture();
                chosen=Drawing.Rectangle.Intersect(shown,Drawing.Rectangle.FromLTRB(
                    (int)Math.Min(a.X,b.X),(int)Math.Min(a.Y,b.Y),(int)Math.Max(a.X,b.X),(int)Math.Max(a.Y,b.Y)));
                overlay.Close();
            };
            overlay.ShowDialog();
            DwmFlush();
            if(chosen.IsEmpty) return result;
            if(initial!=Bounds(target)) throw new InvalidOperationException("看盘窗口已移动，请重新框选。");
            CheckSize(chosen.Width,chosen.Height);
            return string.Join(",",new[]{initial.Width,initial.Height,chosen.X-initial.X,chosen.Y-initial.Y,chosen.Width,chosen.Height});
        }
        static void CheckSize(int w,int h)
        {
            if(w<22 || h<8 || w>768 || h>4320 || (long)w*h>2500000)
                throw new InvalidOperationException("请只框选六位股票代码列，宽度 22 至 768 像素。");
        }
        internal static string Read(IntPtr target,string area)
        {
            return ReadPixels(target,area,null,false);
        }
        internal static string ReadFollow(LinkWindow source,string area,bool testing)
        {
            if(source==null)throw new InvalidOperationException("请先选择看盘窗口。");
            return ReadPixels(source.Handle,area,source,!testing);
        }
        static void VerifySource(LinkWindow source,bool requireFocus)
        {
            if(source!=null && (!LinkReader.IsValid(source) || requireFocus && GetForegroundWindow()!=source.Handle))
                throw new InvalidOperationException("看盘窗口已切换，请回到绑定的行情页。");
        }
        static string ReadPixels(IntPtr target,string area,LinkWindow source,bool requireFocus)
        {
            Drawing.Rectangle initial=Bounds(target);
            uint pid;
            uint thread=GetWindowThreadProcessId(target,out pid);
            if(thread==0)throw new InvalidOperationException("请重新绑定窗口。");
            var fields=(area??"").Split(',');
            var v=new int[6];
            bool valid=fields.Length==6;
            for(int i=0;valid && i<6;i++)
                valid=int.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out v[i]);
            if(!valid || v[0]!=initial.Width || v[1]!=initial.Height || v[2]>v[0]-v[4] || v[3]>v[1]-v[5])
                throw new InvalidOperationException("识别区域无效或窗口尺寸已变化，请重新框选。");
            CheckSize(v[4],v[5]);
            var rect=new Drawing.Rectangle(initial.X+v[2],initial.Y+v[3],v[4],v[5]);
            EnsureClear(target,rect);
            using(var image=new Drawing.Bitmap(rect.Width,rect.Height,PixelFormat.Format32bppRgb))
            {
                VerifySource(source,requireFocus);
                try
                {
                    using(var g=Drawing.Graphics.FromImage(image))
                        g.CopyFromScreen(rect.Location,Drawing.Point.Empty,rect.Size,Drawing.CopyPixelOperation.SourceCopy);
                }
                catch(System.ComponentModel.Win32Exception){throw new InvalidOperationException("暂时无法读取屏幕区域。");}
                uint current;
                if(initial!=Bounds(target) || thread!=GetWindowThreadProcessId(target,out current) || current!=pid)
                    throw new InvalidOperationException("窗口位置或内容已变化，请重新读取。");
                VerifySource(source,requireFocus);
                EnsureClear(target,rect);
                return Extract(image,source!=null);
            }
        }

        // Each row gets its own background to handle stripes, highlights and dark themes.
        // Treat colour difference as ink so saturated red and green prices work on dark rows.
        static byte[] Contrasts(Drawing.Bitmap image)
        {
            int w=image.Width,h=image.Height;
            var data=image.LockBits(new Drawing.Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            var output=new byte[w*h];
            try
            {
                var pixels=new int[w];
                var bins=new int[4096];
                for(int y=0;y<h;y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,0,w);
                    int bg=0,most=0;
                    Array.Clear(bins,0,bins.Length);
                    foreach(int c in pixels)
                    {
                        int k=((c>>12)&3840)|((c>>8)&240)|((c>>4)&15);
                        if(++bins[k]>most){most=bins[k];bg=c;}
                    }
                    // In a tight crop the top or bottom stroke of the six numbers
                    // can fill more than half a line. Prefer matching empty margins.
                    if(pixels[0]==pixels[w-1] && pixels[1]==pixels[0] && pixels[w-2]==pixels[0])
                        bg=pixels[0];
                    int red=(bg>>16)&255,green=(bg>>8)&255,blue=bg&255;
                    for(int x=0;x<w;x++)
                    {
                        int c=pixels[x];
                        int dr=Math.Abs(((c>>16)&255)-red);
                        int dg=Math.Abs(((c>>8)&255)-green);
                        int db=Math.Abs((c&255)-blue);
                        output[y*w+x]=(byte)((dr+dg+db+3*Math.Max(dr,Math.Max(dg,db)))/6);
                    }
                }
            }
            finally{image.UnlockBits(data);}
            return output;
        }

        sealed class Digit
        {
            internal int Width,Height;
            internal ushort[] Bits=new ushort[12];
        }
        static Digit Crop(byte[] ink,int w,int left,int top,int right,int bottom,int cutoff)
        {
            int x0=right,x1=left,y0=bottom,y1=top;
            for(int y=top;y<bottom;y++)
            for(int x=left;x<right;x++)
                if(ink[y*w+x]>=cutoff)
                {
                    x0=Math.Min(x0,x);x1=Math.Max(x1,x+1);
                    y0=Math.Min(y0,y);y1=Math.Max(y1,y+1);
                }
            if(x0>=x1 || y0>=y1)return null;
            var d=new Digit{Width=x1-x0,Height=y1-y0};
            for(int x=0;x<12;x++)
            {
                int col=x0+(2*x+1)*d.Width/24,bits=0;
                for(int y=0;y<16;y++)
                    if(ink[(y0+(2*y+1)*d.Height/32)*w+col]>=cutoff)bits|=1<<y;
                d.Bits[x]=(ushort)bits;
            }
            return d;
        }
        static readonly Dictionary<int,List<Digit[]>> cache=new Dictionary<int,List<Digit[]>>();
        static readonly byte[] bitCounts=Counts();
        static byte[] Counts()
        {
            byte[] a=new byte[65536];
            for(int i=1;i<a.Length;i++)a[i]=(byte)(a[i>>1]+(i&1));
            return a;
        }
        static List<Digit[]> Templates(int size)
        {
            lock(cache)
            {
                List<Digit[]> values;
                if(cache.TryGetValue(size,out values))return values;
                values=new List<Digit[]>();
                int cell=size+8,h=size*2+6;
                using(var image=new Drawing.Bitmap(10*cell,h,PixelFormat.Format32bppRgb))
                using(var g=Drawing.Graphics.FromImage(image))
                foreach(var face in new[]{"Microsoft YaHei UI","SimSun","Segoe UI","Arial","Tahoma","Consolas"})
                foreach(var style in new[]{Drawing.FontStyle.Regular,Drawing.FontStyle.Bold})
                using(var font=new Drawing.Font(face,size,style,Drawing.GraphicsUnit.Pixel))
                for(int render=0;render<4;render++)
                {
                    g.Clear(render>=2?Drawing.Color.Black:Drawing.Color.White);
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    for(int i=0;i<10;i++)
                    {
                        string n=i.ToString(CultureInfo.InvariantCulture);
                        if(render%2==0)
                            Forms.TextRenderer.DrawText(g,n,font,new Drawing.Point(i*cell+4,1),
                                render==2?Drawing.Color.White:Drawing.Color.Black,Forms.TextFormatFlags.NoPadding|Forms.TextFormatFlags.SingleLine);
                        else g.DrawString(n,font,render==3?Drawing.Brushes.White:Drawing.Brushes.Black,i*cell+2,1);
                    }
                    var ink=Contrasts(image);
                    foreach(var threshold in render==0?new[]{120}:new[]{105,151})
                    {
                        var glyphs=new Digit[10];
                        for(int i=0;i<10;i++)glyphs[i]=Crop(ink,cell*10,i*cell,0,(i+1)*cell,h,threshold);
                        if(glyphs.All(x=>x!=null))values.Add(glyphs);
                    }
                }
                cache[size]=values;
                return values;
            }
        }

        // Fit one font to the entire six-digit run. Reject poor or conflicting matches,
        // even when a second guess would happen to form a real stock code.
        static string Match(Digit[] sample,int h)
        {
            int low=Math.Max(9,(int)(h*1.20)-1),high=Math.Min(50,(int)(h*1.52)+2);
            int score=int.MaxValue;
            string winner="";
            int second=int.MaxValue;
            for(int size=low;size<=high;size++)
            foreach(var bank in Templates(size))
            {
                if(Math.Abs(bank[0].Height-h)>2)continue;
                int sum=0,gap=999;
                char[] word=new char[6];
                for(int i=0;i<6;i++)
                {
                    int best=999,runner=999;
                    var a=sample[i];
                    for(int k=0;k<=9;k++)
                    {
                        var b=bank[k];
                        int error=3*Math.Abs(a.Width-b.Width)+2*Math.Abs(a.Height-b.Height);
                        for(int bit=0;bit<12;bit++)error+=bitCounts[a.Bits[bit]^b.Bits[bit]];
                        if(error<best){runner=best;best=error;word[i]=(char)('0'+k);}
                        else if(error<runner)runner=error;
                    }
                    sum+=best;
                    gap=Math.Min(gap,runner-best);
                    if(best>32 || sum>98 || sum>=second){sum=int.MaxValue;break;}
                }
                if(sum==int.MaxValue)continue;
                string text=new string(word);
                if(sum<score)
                {
                    if(winner!=text)second=score;
                    score=sum;winner=text;
                    second=Math.Min(second,sum+gap);
                }
                else if(text!=winner)second=Math.Min(second,sum);
            }
            if(winner=="" || second-score<9)return "";
            string symbol;
            return Tencent.TrySymbol(winner,out symbol)?winner:"";
        }

        static string Row(byte[] ink,int w,int top,int bottom,int cutoff)
        {
            int h=bottom-top;
            var col=new int[w];
            for(int y=top;y<bottom;y++)
            for(int x=0;x<w;x++)if(ink[w*y+x]>=cutoff)col[x]++;
            var starts=new List<int>();
            var ends=new List<int>();
            for(int x=0;x<w;x++)
            {
                if(col[x]==0)continue;
                int left=x;
                while(x<w && col[x]!=0)x++;
                if(x-left==1 && col[left]>=h && (left<4 || w-left<=4))continue;
                starts.Add(left);ends.Add(x);
            }
            if(starts.Count==0 || starts.Count>6)return "";
            int begin=starts[0],last=ends[ends.Count-1];
            double pitch=(last-begin)/6.0;
            if(pitch<h*.40 || pitch>h*1.28)return "";
            if(starts.Count<6)
            {
                // At low resolution adjacent glyphs can touch. Try the tabular pitch.
                string found="";
                for(int advance=(int)Math.Floor(pitch+.667);advance<=Math.Ceiling(pitch);advance++)
                {
                    if(begin+5*advance>=last)continue;
                    starts.Clear(); ends.Clear();starts.Add(begin);
                    for(int i=1;i<6;i++)
                    {
                        int x=begin+advance*i;
                        ends.Add(x);starts.Add(x);
                    }
                    ends.Add(last);
                    var word=ReadRun(ink,w,top,bottom,cutoff,starts,ends,pitch);
                    if(word=="")continue;
                    if(found!="" && word!=found)return "";
                    found=word;
                }
                return found;
            }
            return ReadRun(ink,w,top,bottom,cutoff,starts,ends,pitch);
        }
        static string ReadRun(byte[] ink,int w,int top,int bottom,int cutoff,List<int> starts,List<int> ends,double pitch)
        {
            int h=bottom-top;
            var glyphs=new Digit[6];
            for(int i=0;i<6;i++)
            {
                int left=starts[i],right=ends[i];
                if(i>0 && left-ends[i-1]>h*.7)return "";
                var d=Crop(ink,w,left,top,right,bottom,cutoff);
                if(d==null || d.Height<h*.70 || d.Width>h*1.12 || d.Width>pitch*1.5)return "";
                glyphs[i]=d;
            }
            return Match(glyphs,h);
        }
        internal static string Extract(Drawing.Bitmap image,bool single=false)
        {
            int w=image.Width,h=image.Height;
            CheckSize(w,h);
            var ink=Contrasts(image);
            for(int x=0;x<w;x++)
            {
                int run=0;
                for(int y=0;y<=h;y++)
                {
                    if(y<h && ink[y*w+x]>=56){run++;continue;}
                    if(run>44)for(int i=y-run;i<y;i++)ink[i*w+x]=0;
                    run=0;
                }
            }
            var text=new StringBuilder();
            int start=-1,peak=0,candidates=0;
            for(int y=0;y<=h;y++)
            {
                int count=0,high=0;
                if(y<h)
                for(int x=0;x<w;x++)
                {
                    int v=ink[y*w+x];
                    if(v>=48)count++;
                    high=Math.Max(high,v);
                }
                if(count>=3)
                {
                    if(start<0)start=y;
                    peak=Math.Max(peak,high);
                    continue;
                }
                if(start<0)continue;
                if(y-start>=6 && y-start<=40)
                {
                    // A second visible line makes this unsafe as a single-stock
                    // follow area, even when only one line can be decoded.
                    if(single && ++candidates>1)return "";
                    string a=Row(ink,w,start,y,Math.Max(48,peak*42/100));
                    string b=Row(ink,w,start,y,Math.Max(55,peak*59/100));
                    if(a.Length>0 && b.Length>0 && a!=b) a=b="";
                    string code=a.Length>0?a:b;
                    if(code.Length>0)text.AppendLine(code);
                }
                start=-1;peak=0;
            }
            return text.ToString().TrimEnd();
        }
    }
}
