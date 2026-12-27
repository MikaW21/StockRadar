using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal static partial class UiTests
    {
        static void CheckImportFlow(Radar ui,Preferences p,bool online)
        {
            var main=ui.Window;
            var original=p.Library;
            var codes=ui.importRoster.Keys.OrderBy(x=>x).ToArray();
            int count=online?1200:codes.Length;
            int stocks=p.LiveStocks.Count;
            Check(!p.View.Advanced && !p.Links.Auto && !p.Links.ClipboardWatch && !p.Links.Shortcut && !p.Links.Follow,"unsafe defaults");
            ui.Navigate(0);
            Click(ui,"Import"); Layout(main);
            Capture(main,"import-start");
            var box=Visuals<TextBox>(main).Single(t=>t.Name=="ImportText");
            box.Text="股票代码\t名称\r\n"+string.Join("\r\n",codes.Take(count).Select(s=>s+"\t"+ui.importRoster[s]))+"\r\n"+codes[0]+"\t重复\r\n999999\t无效";
            PressMarket(main,"ImportParse");
            Until(main,()=>Visuals<Button>(main).Any(b=>b.Name=="ConfirmImport"),"Import review",18000);
            Capture(main,"import-preview");
            Check(p.Library.Count==0 && p.LiveStocks.Count==stocks,"Preview edited existing stock list");
            PressMarket(main,"ReviewNext");
            PressMarket(main,"ReviewPrev");
            var find=Visuals<TextBox>(main).Single(t=>t.Name=="ReviewSearch");
            find.Text=codes[6];
            Layout(main);
            Check(Visuals<Button>(main).Count(b=>b.Name=="OmitStock")==1,"Preview code filter");
            PressMarket(main,"ConfirmImport");
            Check(p.Library.Count==count && p.LiveStocks.Count==stocks,"Import count or per-stock list");
            Until(main,()=>ui.report.Count==count && ui.report.Rows!=null && ui.report.Rows.Length==30 &&
                ui.report.Rows.All(x=>p.Library.Contains(x.Code)) && ui.marketBody.Children.Count==30,"Imported market filter",22000);
            ui.Find<Border>("Banner").Visibility=Visibility.Collapsed;
            Capture(main,"import-market");
            var loaded=new Preferences(p.LocalFile);
            Check(loaded.Load(new Engine()) && loaded.Library.SetEquals(p.Library),"Large library settings roundtrip");
            if(!online){
                string path=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p.LocalFile),"full-set-"+Guid.NewGuid().ToString("N")+".txt");
                try{
                    System.IO.File.WriteAllLines(path,codes);
                    ui.OpenImportFiles(new[]{path});
                    Until(main,()=>Visuals<Button>(main).Any(b=>b.Name=="ConfirmImport"),"File drop preview",18000);
                    Check(!Visuals<Button>(main).Single(b=>b.Name=="ConfirmImport").IsEnabled,"Duplicate file enlarged list");
                    Check(p.Library.Count==count,"Duplicate file changed original");
                }finally{ui.CloseOverlay();if(System.IO.File.Exists(path))System.IO.File.Delete(path);}
            }
            Click(ui,"Import");
            PressMarket(main,"ImportSwitch");
            Capture(main,"library");
            var filter=Visuals<TextBox>(main).Single(t=>t.Name=="ReviewSearch");
            filter.Text="无匹配测试";Layout(main);
            Check(!Visuals<Button>(main).Single(b=>b.Name=="ExportLibrary").IsEnabled &&
                !Visuals<Button>(main).Single(b=>b.Name=="CopyLibrary").IsEnabled,"Empty export caused full-list operation");
            filter.Text=codes[0];Layout(main);
            Check(Visuals<Button>(main).Single(b=>b.Name=="CopyLibrary").IsEnabled,"Valid export not enabled");
            PressMarket(main,"OmitStock");
            Check(p.Library.Count==count-1 && !p.Library.Contains(codes[0]),"Remove single import");
            ui.CloseOverlay();
            ui.PresentLinked(codes[0],0,"联动测试");
            var card=ui.linkWindow;
            Layout(card);
            Check(card.Topmost && !card.ShowActivated && ui.linkedCode==codes[0],"Activation or wrong follow code");
            PressMarket(card,"FollowPin");Check(ui.linkedLocked,"Pin failed");
            PressMarket(card,"FollowPin");Check(!ui.linkedLocked,"Unlock failed");
            PressMarket(card,"FollowImport");
            Check(p.Library.Count==count,"Single watch action failed");
            ui.PresentLinked("sh600519",3,"联动测试");
            Check(ui.linkedCode=="sh600519" && p.LiveStocks.Count==stocks,"Passive follow mutated stock list");
            Until(main,()=>Visuals<TextBlock>(card).Any(x=>x.Text.Contains("未找到")||x.Text.StartsWith("最近  ")),"Follow market snapshot");
            Capture(card,"follow");card.Close();
            CheckLinkWorkspace(ui,p);
            Click(ui,"WorkspaceMode");ui.Navigate(3);
            PressMarket(main,"SettingsTab4");Capture(main,"link-settings");
            PressMarket(main,"LinkFollow");
            Check(p.Links.Follow && loaded.Load(new Engine()) && loaded.Links.Follow && !loaded.Links.Auto,"Link setting");
            PressMarket(main,"LinkFollow");
            PressMarket(main,"UseBatch");Click(ui,"Import");Layout(main);
            Check(!Visuals<Button>(main).Any(x=>x.Name=="ImportBatch"),"Disabled batch entry still visible");
            ui.CloseOverlay();PressMarket(main,"UseBatch");
            Click(ui,"WorkspaceMode");ui.Navigate(0);
            Check(ui.CommitLibrary(original),"Restore import settings");
            Console.WriteLine("Large import test passed: "+count+" stocks, paging, search, reload, remove, follow and opt-in controls.");
        }
    }
}
