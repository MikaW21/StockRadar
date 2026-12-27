using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal static partial class UiTests
    {
        sealed class DeskApi : HttpMessageHandler
        {
            internal readonly List<string> Bodies=new List<string>();
            internal bool Wait, Fail;
            internal CancellationToken Last;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken token)
            {
                Last=token;
                var body=await msg.Content.ReadAsStringAsync().ConfigureAwait(false);
                lock(Bodies) Bodies.Add(body);
                if (Wait) await Task.Delay(8000,token).ConfigureAwait(false);
                string reply="{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"role\":\"assistant\",\"status\":\"completed\","+
                    "\"content\":[{\"type\":\"output_text\",\"text\":\"这是本地测试回包。请核对快照和预警各自的时间。\"}]}],"+
                    "\"usage\":{\"input_tokens\":100,\"output_tokens\":50,\"total_tokens\":150}}";
                return new HttpResponseMessage(Fail?HttpStatusCode.Unauthorized:HttpStatusCode.OK) {
                    Content=new StringContent(Fail?"secret-api-error":reply,Encoding.UTF8,"application/json") };
            }
        }
        static void TestEvidence(DateTime now)
        {
            string symbol="sz000001";
            var report=new MarketReport {
                Rows=new[]{new MarketRow { Code=symbol,Via="新浪",Price=10,Prev=9,At="2026-12-18 10:00:00",Open=9.8,
                    Low=9,High=11,Status="监控中",Through="2026-12-17",Hist="腾讯",MA=9.7,MA5=9.8,MA10=9.9,
                    Amount=1200000,VolumeMultiple=1.25,Net=-320000,FlowAt="2026-12-18 09:59:55" }},
                Events=new[]{new MarketEvent {Code=symbol,Rule="穿越均线",Time="2026-12-17 13:00:00",Price=9.2,Detail="阈值已达到"}}
            };
            var sample=AiSnapshot.Create(symbol,"股票甲",true,now,false,null,report,null,"");
            Check(sample.Usable && !sample.Delayed && sample.Facts.Contains("MA20 9.70") &&
                sample.Facts.Contains("2026-12-17 13:00:00") && sample.Facts.Contains("2026-12-18 10:00:00") &&
                sample.Facts.Contains("-32.00 万元") && sample.Facts.Contains("120.00 万元") &&
                sample.Facts.Contains("1.25 倍") && !sample.Facts.Contains("NaN"),"Missing or inaccurate evidence");
            var mixed=AiSnapshot.Create("sh600519","股票乙",true,now,false,null,report,null,"");
            Check(!mixed.Usable && mixed.MA20==0 && mixed.Net==null && !mixed.Facts.Contains("穿越"),"Cross-stock evidence");
            var stale=AiSnapshot.Create(symbol,"股票甲",true,now.AddMinutes(5),false,null,report,null,"");
            Check(stale.Delayed && stale.Status!="盘中快照","Stale quote labelled live");
            Check(!sample.NeedsReview(now.AddSeconds(80),false) && sample.NeedsReview(now.AddSeconds(91),false)
                && sample.NeedsReview(now,true) && sample.NeedsReview(now.AddHours(2),false)
                && sample.NeedsReview(now.AddDays(1),false),"Frozen intraday quote allowed to outlive its session");
            report.Events[0].Kind="combo"; report.Events[0].Rule="个人标题";
            report.Events[0].Detail="个人笔记";
            var paused=AiSnapshot.Create(symbol,"股票甲",true,now,true,null,report,null,"");
            Check(!paused.Facts.Contains("个人") && paused.Status.Contains("暂停"),"Personal strategy title sent to model");
            foreach (string kind in new[]{"up","flow","gold","unknown",null})
            {
                report.Events[0].Kind=kind;
                report.Events[0].Left=20000; report.Events[0].Right=10000;
                var safe=AiSnapshot.Create(symbol,"股票甲",true,now,false,null,report,null,"");
                Check(!safe.Facts.Contains("个人") && safe.Facts.Contains("预警") &&
                    (kind!="flow" || safe.Facts.Contains("阈值 1.00 万元")),"Rule title or personal detail sent: "+kind);
            }
            var bar=AiSnapshot.DescribeBars(new[]{new MarketBar{ Time="2026-12-17",Open=8,High=11,Low=7.4,Close=10}},"日 K","测试");
            Check(bar.Contains("8.00 / 11.00 / 7.40 / 10.00"),"Chart snapshot OHLC order");
            var history=new List<AiMessage>();
            for(int i=0;i<6;i++) { history.Add(new AiMessage("user","问题"+i));history.Add(new AiMessage("assistant","回复"+i)); }
            var complete=AiConversation.Compose(sample,history,"说明涨幅");
            Check(complete.Count==7 && complete[0].Text=="问题3" && complete.Last().Text.Contains(sample.Facts),"History cap or evidence");
            foreach(var x in new[]{"","sk-"+new string('x',25),new string('字',801)}) {
                bool blocked=false;
                try { AiConversation.Compose(sample,history,x); } catch(AiException){blocked=true;}
                Check(blocked,"Unsafe prompt not blocked");
            }
            Check(Radar.OfficialUrl("bj920001",0)=="https://quote.eastmoney.com/bj/920001.html" &&
                Radar.OfficialUrl("sh600519",0)=="https://quote.eastmoney.com/sh600519.html" &&
                Radar.OfficialUrl("sz000001",1)=="https://stockpage.10jqka.com.cn/000001/" &&
                Radar.OfficialUrl("sh000001",0)==null && Radar.OfficialUrl("sz000001?test",1)==null &&
                Radar.OfficialUrl("sh600519",2)==null,"Official site allowlist");
        }
        static void TestUsage(string folder,DateTime now)
        {
            string path=Path.Combine(folder,"usage","pref.xml");
            var meter=new AiBudget(path,now);
            meter.Set(AiBudget.DefaultModel,1);
            string day=meter.Reserve(now);
            meter.Record(day,53);
            var reload=new AiBudget(path,now);
            Check(reload.Count==1 && reload.Tokens==53,"Daily counter was not saved");
            bool blocked=false;
            try { reload.Reserve(now); } catch(AiException) { blocked=true; }
            Check(blocked,"Daily limit bypass");
            reload.Reserve(now.AddDays(1));
            reload.Record(day,50);
            Check(reload.Tokens==0 && reload.Count==1,"Late answer charged to next day");
            string data=Directory.GetFiles(Path.GetDirectoryName(path),"*.txt").Single();
            File.WriteAllText(data,"bad record");
            var damaged=new AiBudget(path,now);
            Check(damaged.Invalid,"Damaged usage file accepted");
            blocked=false;
            try { damaged.Reserve(now); } catch(AiException) { blocked=true; }
            Check(blocked,"Corrupt counter failed open");
        }
        static void CheckAiDesk()
        {
            var now=new DateTime(2026,12,18,10,0,0);
            TestEvidence(now);
            string temp=Path.GetFullPath(Path.GetTempPath());
            string id="StockRadar-AI-"+Guid.NewGuid().ToString("N");
            string folder=Directory.CreateDirectory(Path.Combine(temp,id)).FullName;
            string path=Path.Combine(folder,"config.xml");
            var settings=new Preferences(path){Popup=false,Live=true};
            var ui=new Radar(settings,false);
            var main=ui.Window;
            var fake=new DeskApi();
            try
            {
                TestUsage(folder,now);
                using (var mock=new HttpClient(fake))
                {
                    ui.aiClient=new AiClient(mock);
                    ui.BeijingNow=()=>now;
                    var quoteAt=now;
                    ui.FetchQuotes=codes=>codes.Select(c=>new QuoteSnapshot { Symbol=c,Name="测试行情",Time=quoteAt,
                        Price=12.50, PreviousClose=12, High=12.9, Low=11.6, Change=4.17, VolumeRatio=2.7 }).ToList();
                    ui.FetchChart=(code,stamp)=>new List<TimedPrice>();
                    main.ShowInTaskbar=false; main.ShowActivated=false;
                    main.Show();
                    var first=settings.LiveStocks[0];
                    Until(main,()=>first.Price>0,"Desk: fake quotes");
                    Click(ui,"AiButton");
                    var panel=ui.AiWindow;
                    Layout(panel);
                    var firstId=first.Symbol;
                    Check(panel!=null && ui.AiData.Symbol==firstId && ui.AiData.Usable,"Desk opens on selection");
                    Func<string,Button> key=n=>(Button)panel.FindName(n);
                    Func<string,TextBlock> label=n=>(TextBlock)panel.FindName(n);
                    Action<string> press=n=>{
                        Layout(panel);
                        var b=key(n);
                        Check(b.IsEnabled && b.IsVisible && b.ActualWidth>0,"Inactive AI button: "+n);
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
                        Layout(panel);
                    };
                    var q=(TextBox)panel.FindName("Question");
                    Check(!q.IsUndoEnabled && ((StackPanel)panel.FindName("Range")).IsVisible,"Draft retention or missing price range");
                    var chat=(StackPanel)panel.FindName("Chat");
                    press("Evidence");
                    Check(((TextBox)panel.FindName("DataText")).Text==ui.AiData.Facts,"Preview differs from evidence");
                    press("Return");
                    press("Overview");
                    Check(q.Text.Length>0 && fake.Bodies.Count==0,"Quick question sent by itself");
                    press("Send");
                    Check(((Grid)panel.FindName("Settings")).IsVisible,"Missing key did not open settings");
                    Capture(panel,"ai-settings");
                    var pw=(PasswordBox)panel.FindName("Key");
                    var limit=(TextBox)panel.FindName("Limit");
                    pw.Password="bad"; press("Save");
                    Check(pw.IsVisible && label("SettingsNotice").Text.Length>0,"Invalid key accepted");
                    var secret="sk-"+Guid.NewGuid().ToString("N");
                    var model=(TextBox)panel.FindName("Model");
                    model.Text+=secret; press("Save");
                    Check(model.IsVisible && !File.Exists(Path.Combine(folder,"ai-usage-1.8.txt")),"Appended credential saved as a model");
                    model.Text=AiBudget.DefaultModel;
                    pw.Password=secret;
                    limit.Text="0"; press("Save");
                    Check(pw.IsVisible && !new AiCredentials(path).Exists,"Invalid cap accepted");
                    limit.Text="4"; press("Save");
                    Check(new AiCredentials(path).Load()==secret && !pw.IsVisible && pw.SecurePassword.Length==0 &&
                        fake.Bodies.Count==0,"Key save or silent API request");
                    Check(q.Text.Contains("均线"),"Config lost question draft");
                    Capture(panel,"ai-ready-test");
                    press("Evidence"); press("Return");
                    var start=now;
                    now=now.AddMinutes(3); press("Send");
                    Check(fake.Bodies.Count==0 && label("Status").Text.Contains("核对"),"Frozen quote sent as current");
                    now=start; press("Reload");
                    press("Risk"); press("Send");
                    Until(panel,()=>chat.Children.Count==1,"first fake response");
                    Capture(panel,"ai-response-test");
                    Check(fake.Bodies.Count==1 && fake.Bodies[0].Contains(firstId.ToUpperInvariant()) &&
                        !fake.Bodies[0].Contains(secret) && !fake.Bodies[0].Contains(settings.LiveStocks[1].Symbol.ToUpperInvariant()) &&
                        new AiBudget(path,now).Tokens==150,"Privacy or usage");
                    q.Text="再说明一下"; press("Send");
                    Until(panel,()=>chat.Children.Count==2,"second fake response");
                    Check(fake.Bodies[1].Contains("本地测试回包") && fake.Bodies[1].Contains("再说明一下"),"Missing follow-up history");
                    press("Follow");
                    ui.Locate(settings.LiveStocks[1]);
                    Check(ui.AiData.Symbol==firstId && chat.Children.Count==2,"AI stock lock");
                    press("Follow");
                    Check(ui.AiData.Symbol==settings.LiveStocks[1].Symbol && chat.Children.Count==0 && q.Text=="","History leaked across symbols");
                    fake.Wait=true;
                    press("Overview"); press("Send");
                    Until(panel,()=>fake.Bodies.Count==3,"delayed request");
                    ui.Locate(first);
                    Until(panel,()=>fake.Last.IsCancellationRequested && ui.AiData.Symbol==firstId,"Cancel on stock change");
                    Check(chat.Children.Count==0 && !fake.Bodies[2].Contains("本地测试回包"),"Old chat on new symbol");
                    fake.Wait=false; fake.Fail=true; press("Risk"); press("Send");
                    Until(panel,()=>label("Status").Text.Contains("验证失败"),"API error");
                    Check(!label("Status").Text.Contains("secret") && q.Text.Length>0,"Raw error exposed or draft lost");
                    fake.Fail=false;
                    press("Send");
                    Check(fake.Bodies.Count==4 && label("Status").Text.Contains("上限"),"Daily cap not enforced by desk");
                    press("Config"); press("Delete"); press("Delete");
                    Check(!new AiCredentials(path).Exists,"Key retained");
                    press("Back");
                    ui.PresentLinked("sh600519",3,"测试");
                    PressMarket(ui.linkWindow,"FollowAi");
                    Check(ui.AiData.Symbol=="sh600519","Follow to AI");
                    ui.PresentLinked("sz000001",3,"测试");
                    Check(ui.AiData.Symbol=="sz000001" && fake.Bodies.Count==4,"Auto-follow sent a request");
                    ui.linkWindow.Close();
                    Check(key("Follow").Content.ToString()=="已锁定","Link closed without detaching assistant");
                    ui.SwitchFeed(false);
                    Check(ui.AiWindow==null,"Orphan on simulation");
                    Click(ui,"AiButton"); panel=ui.AiWindow; Layout(panel);
                    Check(!ui.AiData.Live && !key("Send").IsVisible && fake.Bodies.Count==4,"Simulation allowed API use");
                    Capture(panel,"ai-local");
                    panel.Width=panel.MinWidth; panel.Height=panel.MinHeight;
                    Capture(panel,"ai-local-small");
                    press("Config"); Capture(panel,"ai-settings-small");
                    main.Close();
                    Check(ui.AiWindow==null && !panel.IsVisible,"Assistant did not close with parent");
                    Check(File.Exists(path) && !File.ReadAllText(path).Contains(secret),"Key in preferences");
                }
                Console.WriteLine("AI desk passed: preview, mock multi-turn, privacy, follow, cancellation, limit, errors, key deletion, simulation.");
            }
            finally
            {
                if(main.IsVisible) main.Close();
                if (Directory.Exists(folder) && Path.GetFileName(folder)==id &&
                    string.Equals(Path.GetDirectoryName(folder),temp.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(folder,true);
            }
        }
    }
}
