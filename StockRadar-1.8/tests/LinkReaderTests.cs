using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace StockRadar
{
    internal static class LinkReaderTests
    {
        static void Require(bool test,string error)
        {
            if(!test)throw new InvalidOperationException("LinkReader: "+error);
        }

        static LinkReadResult Capture(IntPtr handle,string title,bool batch=false)
        {
            // Only inspect the controlled WPF fixture on this dispatcher, from an
            // MTA worker as UI Automation requires. Leave the WPF pump responsive.
            var job=LinkReader.Bounded(()=>LinkReader.ReadContent(handle,title,batch,5000),6000);
            var frame=new DispatcherFrame();
            var dispatcher=Dispatcher.CurrentDispatcher;
            job.ContinueWith(t=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            return job.GetAwaiter().GetResult();
        }

        static void Fixture()
        {
            var list=new ListBox{SelectionMode=SelectionMode.Multiple};
            foreach(string text in new[]{"000001\t平安银行","贵州茅台（600519）","920001.BJ 纬达光电"})
            {
                var row=new ListBoxItem{Content=text};
                AutomationProperties.SetName(row,text);
                list.Items.Add(row);
            }
            var layout=new StackPanel();
            layout.Children.Add(new TextBlock{Text="000858 其他窗格的内容"});
            layout.Children.Add(new TextBox{Text="300750"});
            var unrelated=new ListBox{Height=28};
            foreach(string name in new[]{"导航","我的股票","公司资料","热点","自选股"})unrelated.Items.Add(name);
            layout.Children.Add(unrelated);
            layout.Children.Add(list);
            var window=new Window{Content=layout,Width=380,Height=200,ShowInTaskbar=false,ShowActivated=false,
                Title="StockRadar UIA 测试",Opacity=.01,WindowStyle=WindowStyle.None,IsHitTestVisible=false};
            try
            {
                window.Show();
                window.UpdateLayout();
                IntPtr h=new WindowInteropHelper(window).Handle;
                Require(!LinkReader.IsValid(new LinkWindow{Handle=h}),"self window accepted as source");
                var none=Capture(h,"东方财富");
                Require(!none.TimedOut && none.Text=="","unselected stock or application name detected");
                var caption=Capture(h,"东方财富  000001.SZ 日线");
                Require(caption.Text=="sz000001" && caption.Channel=="窗口标题","title fallback "+caption.Message);
                var label=(TextBlock)layout.Children[0];
                label.Text="股票代码：ＳＨ６００５１９";
                window.UpdateLayout();
                var labelled=Capture(h,"同花顺");
                Require(labelled.Text=="sh600519" && labelled.Review && labelled.Channel=="代码标签","label fallback "+labelled.Message);
                label.Text="000858 其他窗格的内容";
                window.UpdateLayout();
                list.SelectedIndex=1;
                window.UpdateLayout();
                var chosen=Capture(h,"终端 000001");
                Require(chosen.Text=="sh600519" && chosen.Review && chosen.Channel=="选中行",
                    "conflicting row should override caption for review "+chosen.Text+" "+chosen.Message);
                var same=Capture(h,"终端 600519");
                Require(same.Text=="sh600519" && !same.Review,"matching row and caption");
                Require(Capture(h,"通达信 委托查询 600519").Text=="","private page blocked");
                list.SelectedItems.Add(list.Items[2]);
                var multiple=Capture(h,"终端 000001");
                Require(multiple.Text=="","ambiguous selection");
                var all=Capture(h,window.Title,true);
                Require(all.Partial && !all.TimedOut && all.Text.Split('\n').Length==3 &&
                    new[]{"000001","600519","920001"}.All(all.Text.Contains) &&
                    !all.Text.Contains("000858") && !all.Text.Contains("300750") && !all.Text.Contains("茅台"),
                    "visible codes only "+all.Text);
            }
            finally {window.Close();}
        }

        static void SourcePermissions()
        {
            Require(LinkReader.Classify("chrome","东方财富  600519")=="other","browser title matched");
            Require(LinkReader.Classify("mainfree","东方财富终端")=="east","east client");
            Require(LinkReader.Classify("emoney","益盟")=="ym","ym client");
            Require(LinkReader.Classify("Hexin.EXE","日线 [600519]")=="ths","ths client");
            Require(LinkReader.Classify("TdxW","分时图 000001.SZ")=="tdx","tdx client");
            Require(LinkReader.Classify("Tdx","无关工具")=="other" && LinkReader.Classify("Tdx","通达信")=="tdx","ambiguous process");
            Require(LinkReader.Classify("msedge","同花顺 通达信")=="other","spoofed browser title");
            var options=LinkOptions.Decode("{\"East\":false,\"Auto\":true,\"Method\":1}");
            Require(!options.East && !options.THS && !options.TDX && options.Auto && options.Method==1,"1.6 consent migration");
            var ths=new LinkWindow{Handle=new IntPtr(5),Kind="ths",Title="同花顺 分时",ProcessName="hexin",Started=10,ProcessId=7};
            var tdx=new LinkWindow{Handle=new IntPtr(6),Kind="tdx",Title="通达信",ProcessName="tdxw",Started=11,ProcessId=8};
            Require(!LinkReader.Allowed(ths,options,null) && !LinkReader.Allowed(tdx,options,tdx),"disabled known source via binding");
            options.THS=true;
            Require(LinkReader.Allowed(ths,options,null) && !LinkReader.Allowed(tdx,options,null),"independent sources");
            options.TDX=true;options.Method=3;
            options=LinkOptions.Decode(options.Encode());
            Require(options.THS && options.TDX && options.Method==3 && !LinkReader.Allowed(tdx,options,ths),"caption method roundtrip and pinned scope");
            ths.Title="同花顺 资金账户 600519";
            Require(!LinkReader.Allowed(ths,options,null) && !LinkReader.Allowed(ths,options,ths),"sensitive window");
            var selected=new LinkWindow{Handle=new IntPtr(500),ProcessId=8,ProcessName="fixture",Kind="other",Started=1};
            var other=new LinkWindow{Handle=new IntPtr(501),ProcessId=8,ProcessName="fixture",Kind="other",Started=1};
            Require(LinkReader.Allowed(selected,options,selected) && !LinkReader.Allowed(other,options,selected),"binding by handle");
            Require(!LinkReader.Allowed(selected,options,null),"other requires explicit binding");
            other.Handle=selected.Handle;
            other.Started++;
            Require(!LinkReader.Allowed(other,options,selected),"stale process binding");
            options.YM=options.East=options.Other=false;
            Require(!LinkReader.Allowed(selected,options,selected),"other disabled");
            Require(!LinkReader.Allowed(new LinkWindow{Kind="ym"},options,null),"disabled source");
            Require(!LinkReader.Allowed(new LinkWindow{Kind="east"},options,null),"disabled source");
        }
        static void Stability()
        {
            var debounce=new LinkStability();
            var first=new LinkWindow{Handle=new IntPtr(830),ProcessId=12,ProcessName="hexin",Kind="ths",Started=3};
            var next=new LinkWindow{Handle=new IntPtr(831),ProcessId=12,ProcessName="hexin",Kind="ths",Started=3};
            var read=new LinkReadResult{Channel="窗口标题"};
            Require(!debounce.Confirm(first,"sh600519",read,0),"one observation was sufficient");
            Require(!debounce.Confirm(first,"sz000001",read,650),"transition not suppressed");
            Require(!debounce.Confirm(next,"sz000001",read,1300),"cross-window confirmation");
            Require(debounce.Confirm(next,"sz000001",read,1950),"stable observation ignored");
            read.Channel="选中行";
            Require(!debounce.Confirm(next,"sz000001",read,2600),"cross-channel confirmation");
            read.Review=true;
            Require(!debounce.Confirm(next,"sz000001",read,3250),"review flag changed");
            Require(!debounce.Confirm(next,"sz000001",read,9999),"stale observation");
            debounce.Clear();
            Require(!debounce.Confirm(next,"sz000001",read,10649),"pending state leaked past reset");
        }
        static void AreaScope()
        {
            using(var bitmap=new System.Drawing.Bitmap(160,80,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            using(var graphics=System.Drawing.Graphics.FromImage(bitmap))
            using(var font=new System.Drawing.Font("Microsoft YaHei UI",16,System.Drawing.GraphicsUnit.Pixel)){
                graphics.Clear(System.Drawing.Color.White);
                graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                graphics.DrawString("600519",font,System.Drawing.Brushes.Black,6,1);
                graphics.DrawString("000001",font,System.Drawing.Brushes.Black,6,40);
                Require(RegionReader.Extract(bitmap,true)=="","multi-row area accepted for follow");
                graphics.Clear(System.Drawing.Color.White);
                graphics.DrawString("600519",font,System.Drawing.Brushes.Black,6,1);
                graphics.DrawString("19.42%",font,System.Drawing.Brushes.Black,6,40);
                Require(RegionReader.Extract(bitmap,true)=="","partially decoded area accepted for follow");
            }
        }
        public static void Run()
        {
            SourcePermissions();
            Stability();
            AreaScope();
            Require(LinkReader.SingleCode("贵州茅台 (600519)")=="sh600519","parenthesized code");
            Require(LinkReader.SingleCode("SH600519 600519.SH")=="sh600519","repeated symbol");
            Require(LinkReader.SingleCode("同花顺 · 贵州茅台【沪Ａ：６００５１９】")=="sh600519","fullwidth title");
            Require(LinkReader.SingleCode("通达信【深市 000001】平安银行")=="sz000001","Chinese exchange");
            Require(LinkReader.SingleCode("同花顺 北证：920001")=="bj920001","Beijing exchange");
            Require(LinkReader.SingleCode("600519.XSHG")=="sh600519","MIC symbol");
            Require(LinkReader.SingleCode("沪000001")==null && LinkReader.SingleCode("上证 000001")==null,"index code with Chinese prefix");
            Require(LinkReader.SingleCode("上证综指 000001")==null && LinkReader.SingleCode("港股 000001")==null,"index and overseas");
            Require(LinkReader.SingleCode("沪深300 000300")==null,"index title without an exchange");
            Require(LinkReader.SingleCode("成交量：600519")==null && LinkReader.SingleCode("000001 成交量：600519")=="sz000001","volume mistaken for code");
            Require(LinkReader.SingleCode("深600519")==null && LinkReader.SingleCode("SH600519.SZ")==null,"conflicting markets");
            Require(LinkReader.SingleCode("SZ600519")==null,"wrong market");
            Require(LinkReader.SingleCode("上证指数 000001")==null,"index confused with stock");
            Require(LinkReader.SingleCode("账户 600519")==null,"account field");
            Require(LinkReader.SingleCode("600519 000001")==null,"multiple symbols");
            Require(LinkReader.SingleCode("20261221 1.600519 600519.70 0000012 sh000001")==null,"numbers and index");
            Require(LinkReader.ReadAsync(null).GetAwaiter().GetResult().Text=="","invalid source");
            using(var release=new ManualResetEventSlim())
            {
                try
                {
                    var result=LinkReader.Bounded(()=>{release.Wait(2000);return new LinkReadResult();},80).GetAwaiter().GetResult();
                    Require(result.TimedOut && result.Partial,"blocking provider");
                }
                finally {release.Set();}
            }
            Fixture();
            Console.WriteLine("LinkReader consent migration, 4 client profiles, stability, privacy, timeout, captions, selected and visible rows passed.");
        }
    }
}
