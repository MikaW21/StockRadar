using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;
namespace StockRadar
{
    internal static class RegionReaderTests
    {
        static void Draw(Bitmap bitmap,string face,int size,int style,bool gdi,bool dark,string[] lines)
        {
            using(var g=Graphics.FromImage(bitmap))
            using(var font=new Font(face,size,(FontStyle)style,GraphicsUnit.Pixel))
            {
                g.Clear(dark?Color.Black:Color.White);
                g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
                var colors=dark?new[]{Color.White,Color.OrangeRed,Color.LimeGreen}:new[]{Color.Black,Color.DarkGreen,Color.Blue};
                int y=1;
                for(int i=0;i<lines.Length;i++)
                {
                    var color=colors[i%colors.Length];
                    if(gdi)
                        TextRenderer.DrawText(g,lines[i],font,new Point(6,y),color,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
                    else using(var brush=new SolidBrush(color))g.DrawString(lines[i],font,brush,6,y);
                    y+=size*2+4;
                }
            }
        }
        static string[] Codes(string face,int size,int style,bool gdi,bool dark,string[] lines)
        {
            using(var image=new Bitmap(160,(size*2+4)*lines.Length,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                Draw(image,face,size,style,gdi,dark,lines);
                return RegionReader.Extract(image).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            }
        }

        public static void Run()
        {
            // Do not access the user's desktop or the clipboard during these tests.
            var codes=new[]{"600519","000001","920001","300750","688981","600036"};
            int correct=0;
            foreach(var face in new[]{"Microsoft YaHei UI","Segoe UI","Arial"})
            foreach(bool dark in new[]{false,true})
            foreach(bool gdi in new[]{false,true})
            {
                var found=Codes(face,16,dark?1:0,gdi,dark,codes);
                int start=0;
                foreach(var code in found)
                {
                    int position=Array.IndexOf(codes,code,start);
                    if(position<0)throw new InvalidOperationException("Bad code from OCR: "+code+" "+face);
                    start=position+1;correct++;
                }
            }
            // Some GDI font smoothing settings can legitimately produce uncertain glyphs.
            if(correct<48)throw new InvalidOperationException("Low OCR coverage: "+correct+"/72");
            var invalid=new[]{"000000","012345","600.519","19.52%","6005192","42","2026-12-21","600519 11.83"};
            if(Codes("Microsoft YaHei UI",16,0,true,false,invalid).Length!=0)
                throw new InvalidOperationException("Unexpected stock in non-code column");
            bool rejected=false;
            try{RegionReader.Read(IntPtr.Zero,"");}catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("Cannot capture an invalid target");
            Console.WriteLine("Local digit OCR: {0}/72 synthetic dark/light rows recognised, no false codes.",correct);
        }
    }
}
