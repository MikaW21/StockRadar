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
                Require(caption.Text=="sz000001","title fallback "+caption.Message);
                list.SelectedIndex=1;
                window.UpdateLayout();
                var chosen=Capture(h,"终端 000001");
                Require(chosen.Text=="sh600519","selected row should override the caption, found "+chosen.Text+" "+chosen.Message);
                list.SelectedItems.Add(list.Items[2]);
                var multiple=Capture(h,"终端 000001");
                Require(multiple.Text=="","ambiguous selection");
                var all=Capture(h,window.Title,true);
                Require(all.Partial && !all.TimedOut && all.Text.Split('\n').Length==3 &&
                    new[]{"000001","600519","920001"}.All(all.Text.Contains) &&
                    !all.Text.Contains("000858") && !all.Text.Contains("300750"),"visible rows "+all.Text);
            }
            finally {window.Close();}
        }

        public static void Run()
        {
            Require(LinkReader.Classify("chrome","东方财富  600519")=="other","browser title matched");
            Require(LinkReader.Classify("mainfree","东方财富终端")=="east","east client");
            Require(LinkReader.Classify("emoney","益盟")=="ym","ym client");
            var selected=new LinkWindow{Handle=new IntPtr(500),ProcessId=8,ProcessName="fixture",Kind="other",Started=1};
            var other=new LinkWindow{Handle=new IntPtr(501),ProcessId=8,ProcessName="fixture",Kind="other",Started=1};
            Require(LinkReader.Allowed(selected,false,false,selected) && !LinkReader.Allowed(other,true,true,selected),"binding by handle");
            other.Handle=selected.Handle;
            other.Started++;
            Require(!LinkReader.Allowed(other,true,true,selected),"stale process binding");
            Require(!LinkReader.Allowed(new LinkWindow{Kind="ym"},true,false,null),"disabled source");
            Require(!LinkReader.Allowed(new LinkWindow{Kind="east"},false,true,null),"disabled source");
            Require(LinkReader.SingleCode("贵州茅台 (600519)")=="sh600519","parenthesized code");
            Require(LinkReader.SingleCode("SH600519 600519.SH")=="sh600519","repeated symbol");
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
            Console.WriteLine("LinkReader source scope, timeout, title, selection and visible batch tests passed.");
        }
    }
}
