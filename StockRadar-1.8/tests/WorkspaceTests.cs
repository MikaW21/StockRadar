using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

namespace StockRadar
{
    internal static partial class UiTests
    {
        static void CheckWorkspace(Radar ui,Preferences prefs,bool online)
        {
            var main=ui.Window;
            Check(!prefs.View.Advanced,"Expected simple view on first start");
            Click(ui,"WorkspaceMode");
            Check(prefs.View.Advanced,"Mode toggle failed");
            ui.Find<Border>("Banner").Visibility=Visibility.Collapsed;
            ui.Navigate(4);
            PressMarket(main,"ScanHealth");
            Capture(main,online?"health":"health-offline");
            ui.CloseOverlay();
            Check(Radar.HealthLabel(new MarketReport {Live=true,Received=800,Fresh=0,Total=800},false,false).Contains("时效"),"Stale quote warning");
            Check(Radar.HealthLabel(new MarketReport {Live=false,Received=800,Total=800},false,false).Contains("快照"),"Off hours timestamp");
            Check(Radar.HealthLabel(ui.report,true,false).Contains("暂停"),"Paused market health");
            ui.Navigate(1,true);
            Capture(main,"advanced");
            PressMarket(main,"SourceSettings");
            if (online)
            {
                PressMarket(main,"SourceProbe");
                var whileProbing=ui.scanner.Request("popups");
                Until(main,()=>whileProbing.IsCompleted,"Parallel alerts");
                Check(whileProbing.Result.Error==null,"Alert transport stalled");
                Until(main,()=>Visuals<Button>(main).Any(b=>b.Name=="SourceProbe" && b.IsEnabled),"Source test",18000);
                Capture(main,"sources-online");
            }
            else Capture(main,"sources");
            PressMarket(main,"SourceApply");
            if(!online)
            {
                int before=ui.report.Config.Rules.Length;
                PressMarket(main,"NewCombination");
                Layout(main);
                Visuals<TextBox>(main).Single(t=>t.Name=="ComboTitle").Text="组合联测";
                PressMarket(main,"ImportedOnly");
                PressMarket(main,"ComboAccept");
                Check(!ui.Find<Grid>("Overlay").IsVisible,"Draft not accepted");
                Click(ui,"WorkspaceMode"); Click(ui,"WorkspaceMode");
                PressMarket(main,"MarketSave");
                Until(main,()=>ui.report.Config.Rules.Length==before+1,"Persist combo settings");
                var rules=ui.scanner.Request("state").Result.Config.Rules;
                Check(rules.Any(r=>r.Kind=="combo" && r.Title=="组合联测" && r.ImportedOnly),"Combo settings missing");
                var file=new JavaScriptSerializer().Serialize(rules);
                Check(Radar.ParseStrategyFile(file).Length==before+1,"Rules export");
                bool failed=false;
                try { Radar.ParseStrategyFile("[]"); } catch (InvalidDataException){failed=true;}
                Check(failed,"Accepted invalid import");
                ui.Navigate(0); Layout(main);
                ui.EditGroup(prefs.LiveStocks[0]);Layout(main);
                Visuals<TextBox>(main).Single(t=>t.Name=="GroupName").Text="关注";
                PressMarket(main,"ApplyGroup");
                Check(prefs.View.Groups.ContainsKey(prefs.LiveStocks[0].Symbol),"Group assignment");
                ui.Navigate(3);PressMarket(main,"SettingsTab2");
                Capture(main,"display-options");
                var saved=new Preferences(prefs.LocalFile);
                Check(saved.Load(new Engine()) && saved.View.Advanced && saved.View.Groups.Count==1,"Settings roundtrip");
                main.Width=main.MinWidth;main.Height=main.MinHeight;
                ui.Navigate(1,true);Capture(main,"advanced-compact");
                main.Width=1290;main.Height=700;
                CheckEventHistory(ui);
                CheckSignalWindow(ui);
                ui.Find<Border>("Banner").Visibility=Visibility.Collapsed;
            }
            Click(ui,"WorkspaceMode");ui.Navigate(0);
            Check(!prefs.View.Advanced,"Simple view toggle failed");
            Console.WriteLine("Desktop modes, settings and source controls passed.");
        }
    }
}
