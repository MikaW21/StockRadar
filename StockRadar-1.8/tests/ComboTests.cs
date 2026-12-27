using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

namespace StockRadar
{
    internal static class ComboTests
    {
        internal static void Run() { UiTests.ExerciseComboEditor(); }
    }

    internal static partial class UiTests
    {
        internal static void ExerciseComboEditor()
        {
            Check(ConditionChoice.ValidTimes("09:35","14:42") && ConditionChoice.ValidTimes("",""),"Valid session");
            Check(!ConditionChoice.ValidTimes("11:31","12:56") && !ConditionChoice.ValidTimes("14:00","13:00") &&
                  !ConditionChoice.ValidTimes("09:00","15:00"),"Invalid session");
            Check(ConditionChoice.Codes("600036，300750 600036")=="600036,300750" &&
                ConditionChoice.Codes("6000a1")==null && ConditionChoice.Codes("、")==null,"Ticker codes");
            Check(ConditionChoice.Decode("[{}]")==null && ConditionChoice.Decode("[]")==null,"Invalid expression");
            var expression=ConditionChoice.Items.Select(c=>c.Default()).Take(8).ToArray();
            Check(ConditionChoice.Decode(new JavaScriptSerializer().Serialize(expression)).Length==8,"Condition round trip");

            var path=Path.Combine(Path.GetTempPath(),"StockRadar-Combo-"+Guid.NewGuid().ToString("N")+".xml");
            var settings=new Preferences(path) { Live=false, Popup=false };
            var ui=new Radar(settings,false);
            var main=ui.Window;
            main.ShowActivated=false;
            main.ShowInTaskbar=false;
            try
            {
                main.Show();
                var draft=new MarketConfig { Rules=new MarketRule[0] };
                int edits=0;
                Action done=()=>edits++;
                ui.EditCombination(draft,null,done);
                Layout(main);
                Func<string,TextBox> field=name=>Visuals<TextBox>(main).Single(t=>t.Name==name);
                field("ComboTitle").Text="日线上穿与放量";
                field("ComboValue1").Text="2.35";
                PressMarket(main,"ComboAdd");
                Check(field("ComboValue1").Text=="2.35","Adding condition discarded edits");
                PressMarket(main,"ComboDelete2");
                PressMarket(main,"ComboSkipST");
                field("ComboStart").Text="09:45";
                field("ComboEnd").Text="14:50";
                Capture(main,"combo-editor");
                field("ComboDays0").Text="1";
                PressMarket(main,"ComboAccept");
                Check(edits==0 && draft.Rules.Length==0,"Invalid expression saved");
                field("ComboDays0").Text="10";
                PressMarket(main,"ComboAccept");
                var item=draft.Rules.Single();
                Check(edits==1 && item.SkipST && item.Title=="日线上穿与放量" && item.Begin=="09:45","Draft add failed");
                var parsed=ConditionChoice.Decode(item.Combo);
                Check(parsed.Length==2 && parsed[0].N==10 && parsed[1].Value==2.35,"Wrong expression");
                var twin=Radar.DuplicateRule(item);
                Check(twin.ID!=item.ID && !twin.Enabled && twin.Combo==item.Combo,"Duplicate lost settings");

                ui.EditCombination(draft,item,done);Layout(main);
                field("ComboTitle").Text="临时修改";
                ui.CloseOverlay();
                Check(item.Title=="日线上穿与放量" && edits==1,"Cancelled changes saved");
                var originalID=item.ID;
                ui.EditCombination(draft,item,done); Layout(main);
                field("ComboTitle").Text="上穿与放量";
                PressMarket(main,"ComboAccept");
                item=draft.Rules.Single();
                Check(edits==2 && item.ID==originalID && item.Title=="上穿与放量","Apply draft");
                ui.EditFilter(item,done);Layout(main);
                PressMarket(main,"ComboWatch");
                PressMarket(main,"ComboSkipBJ");
                field("ComboStart").Text="14:59";
                PressMarket(main,"ComboAccept");
                Check(edits==2,"Invalid time range accepted");
                field("ComboStart").Text="09:50";
                PressMarket(main,"ComboAccept");
                Check(edits==3 && item.SkipBJ && item.Codes.Contains("600036"),"Filter edits not saved");
                Console.WriteLine("Combination editor, condition validation, copy, cancel, filters passed.");
            }
            finally
            {
                if(main.IsVisible)main.Close();
                if(File.Exists(path))File.Delete(path);
            }
        }
    }
}
