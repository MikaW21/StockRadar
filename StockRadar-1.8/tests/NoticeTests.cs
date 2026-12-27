using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal static class NoticeTests
    {
        static void Assert(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("Notice: "+reason);
        }

        public static void Run()
        {
            var n=NoticeOptions.Read(null);
            Assert(!n.Sound && !n.Speech && n.Merge && n.Size==-1 && n.Position==-1,"legacy defaults");
            n.Sound=n.Speech=true;
            n.Level=2; n.Fields=15; n.Click=3; n.Frequency=1;
            n=NoticeOptions.Read(n.Encode());
            Assert(n.Sound && n.Speech && n.Fields==15 && n.Level==2 && n.Click==3 && n.Frequency==1,"round-trip");
            foreach (var input in new[]{"{","[]","{\"Level\":7,\"Speech\":true}","{\"Level\":\"abc\"}","{\"Minutes\":-1}"})
                Assert(!NoticeOptions.Read(input).Speech,"invalid settings fail closed");
            var hit=new MarketEvent { Code="sh600116", Name="示例股票", ID="test-1", Rule="突破前高", Price=13.16,
                Time="2026-12-21 10:10:00" };
            var now=new DateTime(2026,12,21,10,10,0);
            string words=n.Words(hit);
            Assert(words.Contains("6 0 0 1 1 6") && words.Contains(hit.Name) && words.Contains(hit.Rule),"selected speech fields");
            n.Fields=8;
            Assert(n.Words(hit)==hit.Rule,"strategy-only speech");
            var ledger=new NoticeLedger();
            Assert(ledger.Admit(hit,n,now,null),"first signal");
            hit.Time="2026-12-21 10:15:30";
            Assert(!ledger.Admit(hit,n,now.AddMinutes(5),null),"once per run");
            var next=new MarketEvent {Code=hit.Code, ID="second", Rule="均线金叉",Time=hit.Time};
            Assert(ledger.Admit(next,n,now,null),"independent strategy ids");
            n.Frequency=3;n.Minutes=5;
            ledger=new NoticeLedger();
            Assert(ledger.Admit(hit,n,now,null),"interval first");
            hit.Time="2026-12-21 10:16:30";
            Assert(!ledger.Admit(hit,n,now.AddMinutes(4),null),"interval blocked");
            Assert(ledger.Admit(hit,n,now.AddMinutes(5),null),"interval reached");
            var urgent=new NoticeItem(hit,n);
            var normal=new NoticeItem(next,new NoticeOptions());
            var group=NoticeItem.Rows(new[]{normal,urgent});
            Assert(group.Length==1 && group[0].Hit==hit && group[0].Titles.Length==2,"same stock, priority first");
            n.Merge=false;
            Assert(NoticeItem.Rows(new[]{normal,urgent}).Length==2,"unmerged");
            string root=Path.Combine(Path.GetTempPath(),"StockRadar-notice-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                n.Frequency=2;
                ledger=new NoticeLedger();
                Assert(ledger.Admit(hit,n,now,root) && ledger.Flush(),"daily first");
                ledger=new NoticeLedger();
                Assert(!ledger.Admit(hit,n,now.AddHours(1),root),"daily after restart");
                Assert(ledger.Admit(hit,n,now.AddDays(1),root) && ledger.Flush(),"next day reset");
            }
            finally
            {
                File.Delete(Path.Combine(root,"notices.today"));
                Directory.Delete(root);
            }
            Console.WriteLine("Notice options, merge, speech fields, frequency and daily persistence passed.");
        }
    }

    internal static partial class UiTests
    {
        static void CheckNoticeEditor(Radar ui)
        {
            var main=ui.Window;
            var rule=new MarketRule { Kind="up", ID="notice-demo", N=20, Enabled=true, Popup=true, Notice=new NoticeOptions {
                Level=1, Click=2, Size=2, Position=1, Seconds=-1, Frequency=2 }.Encode() };
            bool applied=false;
            ui.EditNotice(rule,()=>applied=true);
            PressMarket(main,"NoticeSound");
            PressMarket(main,"NoticeSpeech");
            Capture(main,"notice-editor");
            PressMarket(main,"NoticePreview");
            var preview=ToolWindow(main);
            Capture(preview,"notice-big");
            Check(preview.ShowActivated==false && preview.Topmost && preview.Width>450 &&
                Math.Abs(preview.Left-SystemParameters.WorkArea.Left-12)<2,"Market popup corner and large text");
            Check(!NoticeOptions.Read(rule.Notice).Sound && !applied,"Preview applied the draft");
            preview.Close();
            PressMarket(main,"NoticeApply");
            var settings=NoticeOptions.Read(rule.Notice);
            Check(applied && settings.Speech && settings.Sound && settings.Seconds==-1 && settings.Position==1 &&
                settings.Size==2 && settings.Click==2 && settings.Level==1 && settings.Frequency==2,"Notice editor apply");
            Check(!main.IsActive || ui.marketToast==null,"Preview leaked after apply");
            Console.WriteLine("Notification editor preview and apply passed.");
        }
    }
}
