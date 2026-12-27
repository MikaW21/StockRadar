using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StockRadar
{
    internal partial class Radar
    {
        void RuleActions(Button b,MarketConfig config,MarketRule rule)
        {
            Menu(b,new[]{"复制为新策略","移除此策略"},-1,k=>{
                var list=config.Rules.ToList();
                if (k==0)
                {
                    if (list.Count>=24) { Say("最多保存 24 条策略");return; }
                    var copy=DuplicateRule(rule);
                    copy.Enabled=false;
                    list.Insert(list.IndexOf(rule)+1,copy);
                }
                else
                {
                    if (list.Count==1) { Say("请至少保留一条策略，可以关闭扫描");return; }
                    list.Remove(rule);
                }
                config.Rules=list.ToArray();
                RedrawDraft();
                Say("已更新草稿，保存扫描设置后生效");
            });
        }
        internal static MarketRule[] ParseStrategyFile(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text)>180000)
                throw new InvalidDataException("策略文件为空或过大");
            var rules=new JavaScriptSerializer { RecursionLimit=15 }.Deserialize<MarketRule[]>(text);
            string[] valid={"up","down","gold","dead","flow","kd","vol","div","near","kdvol","combo"};
            if(rules==null || rules.Length==0 || rules.Length>24 || rules.Any(r=>r==null ||
                !valid.Contains(r.Kind) || string.IsNullOrWhiteSpace(r.Scope) || string.IsNullOrWhiteSpace(r.ID) ||
                (r.Title??"").Length>80 || (r.Kind=="combo" && ConditionChoice.Decode(r.Combo)==null)) ||
                rules.Select(r=>r.ID).Distinct().Count()!=rules.Length)
                throw new InvalidDataException("请使用 StockRadar 导出的完整策略文件");
            foreach(var r in rules)
                foreach(var part in new[]{r.Notice,r.Combo})
                    if(!string.IsNullOrEmpty(part))
                        new JavaScriptSerializer {RecursionLimit=15}.DeserializeObject(part);
            return rules;
        }
        static string ReadSmall(string file,int limit)
        {
            if(new FileInfo(file).Length>limit)throw new InvalidDataException("文件过大");
            return File.ReadAllText(file,Encoding.UTF8);
        }
        Button StrategyFiles(MarketConfig config)
        {
            var btn=ActionButton("管理策略  ▾",()=>{},"Light");
            btn.Name="ManageRules";
            btn.Click+=delegate { Menu(btn,new[]{"导入策略…","导出本页策略…","撤销未保存的修改"},-1,k=>{
                try
                {
                    if(k==2) {scanDraft=null; RedrawDraft(); Say("已恢复上次保存的策略");return;}
                    const string filter="StockRadar 策略 (*.json)|*.json";
                    if(k==1)
                    {
                        var dialog=new SaveFileDialog { FileName="StockRadar-策略.json",Filter=filter };
                        if(dialog.ShowDialog(Window)==true)
                        {
                            File.WriteAllText(dialog.FileName,new JavaScriptSerializer().Serialize(config.Rules),new UTF8Encoding(false));
                            Say("已导出 "+config.Rules.Length+" 条策略和通知设置");
                        }
                        return;
                    }
                    var file=new OpenFileDialog {Filter=filter};
                    if(file.ShowDialog(Window)!=true)return;
                    var list=ParseStrategyFile(ReadSmall(file.FileName,180000));
                    if (MessageBox.Show(Window,"用导入的 "+list.Length+" 条策略替换本页草稿？点击「保存扫描设置」后才会生效。",
                        "导入策略",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                    config.Rules=list;
                    RedrawDraft();
                    Say("已导入草稿，请核对条件和通知后保存");
                }
                catch(Exception ex){Say("策略文件处理失败 · "+ex.GetBaseException().Message);}
            }); };
            return btn;
        }
        void SettingsFile(bool export)
        {
            try
            {
                const string fmt="StockRadar 个人设置 (*.xml)|*.xml";
                if(export)
                {
                    var d=new SaveFileDialog {FileName="StockRadar-个人设置.xml",Filter=fmt};
                    if(d.ShowDialog(Window)!=true)return;
                    if(!prefs.Save(engine)) throw new IOException();
                    File.Copy(prefs.LocalFile,d.FileName,true);
                    Say("已导出个人设置和自选股");
                    return;
                }
                var file=new OpenFileDialog {Filter=fmt};
                if(file.ShowDialog(Window)!=true)return;
                var incoming=new Preferences(file.FileName);
                var isolated=new Engine();
                if(!incoming.LoadFrom(isolated,file.FileName)) { Say("设置文件无效，未更改当前设置");return; }
                if(MessageBox.Show(Window,"将替换自选、分组、重点策略和界面设置，并合并导入名单。本机联动权限、全市场策略、当前行情模式和开机启动选项保持不变。是否继续？",
                    "导入个人设置",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                bool live=Real;
                var links=prefs.Links;
                var library=prefs.Library;
                if(library.Union(incoming.Library).Count()>10000){ Say("合并后的导入自选超过一万只");return; }
                if(!prefs.LoadFrom(engine,file.FileName)){Say("读取失败，请检查文件");return;}
                prefs.Links=links;
                prefs.Library.UnionWith(library);
                libraryId=Guid.NewGuid().ToString("N");
                ResetLinkSession();
                prefs.Live=live;
                ResetDesktopLists();
                Say("个人设置已导入");
            }
            catch(Exception){Say("无法处理设置文件，请检查文件权限和格式");}
        }
        void ResetDesktopLists()
        {
            clock.Stop();
            InvalidateRequests();
            if(mini!=null)mini.Close();
            if(toast!=null)toast.Close();
            ResetMarketPopups();
            if(speech!=null)speech.SpeakAsyncCancelAll();
            lastSimulation=lastReal=null;
            current=Stocks.FirstOrDefault(s=>s.Watched)??Stocks[0];
            all=!current.Watched;
            selectedGroup="";
            historyDates.Clear();
            quotes.Clear();
            foreach(var item in engine.Stocks.Concat(prefs.LiveStocks)) quotes.Add(item,MakeRow(item));
            Stack("Rows").Children.Clear();
            Find<TextBox>("Search").Clear();
            prefs.View.Advanced=prefs.View.Advanced && scannerEnabled;
            ApplyDisplay();
            HeaderLayout();
            settingsTab=0;
            Save(); Navigate(3);
            StartClock();
            if (Real) RequestView();
        }
    }
}
