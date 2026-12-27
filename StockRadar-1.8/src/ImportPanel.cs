using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace StockRadar
{
    internal partial class Radar
    {
        // Only one page of the review list is rendered. All filters and mutations use stock IDs.
        sealed class ImportPanel
        {
            readonly Radar ui;
            LinkOptions options { get {return ui.prefs.Links;} }
            readonly Grid grid=Sections(42,48,52,0,50);
            readonly DockPanel bar=new DockPanel(),footer=new DockPanel();
            readonly Grid body=new Grid();
            readonly TextBlock summary=Txt("",13,Ink,true),note=Txt("",12,Muted);
            StackPanel rows;
            readonly HashSet<string> excluded=new HashSet<string>();
            string[] items;
            ImportResult result;
            int page,job;
            bool library;
            string origin;
            Button source,apply,previous,next,copyCodes,export;
            string[] filtered;
            TextBlock pageLabel;
            TextBox search;
            LinkWindow target;
            internal ImportPanel(Radar owner){ui=owner;}
            Button Key(string name,string label,Action action,string style="Light")
            {
                var b=ui.ActionButton(label,action,style);b.Name=name;return b;
            }
            void Status(string detail,string hint,bool bad=false)
            {
                summary.Text=detail;summary.Foreground=B(bad?"#AB550A":Ink);
                note.Text=hint;note.ToolTip=hint;
                summary.TextTrimming=note.TextTrimming=TextTrimming.CharacterEllipsis;
            }
            bool Current(int n){return n==job && !ui.closed && grid.IsVisible;}
            void SetTarget()
            {
                if(source==null)return;
                source.Content=WithIcon(null,target==null?"选择窗口":LinkReader.SourceName(target),Muted,true);
                source.ToolTip=target==null?"选择需要读取的看盘窗口":target.Title;
            }
            void Choose(Action ready)
            {
                ui.ChooseLinkWindow(source,w=>{target=w;SetTarget();if(w!=null && ready!=null)ready();});
            }
            internal void Show(bool manage,ImportResult initial,string title,bool auto)
            {
                library=manage;
                grid.Name="StockImport";
                var head=new DockPanel();
                Right(head,ui.CloseKey());
                var switcher=Key("ImportSwitch",manage?"＋ 导入股票":"管理名单  "+ui.prefs.Library.Count.ToString("N0"),()=>{
                    ui.CloseOverlay();
                    new ImportPanel(ui).Show(!library,null,null,false);
                });
                Right(head,Spaced(switcher,0,10));
                Right(head,Spaced(Key("LinkOptions","联动设置",()=>{
                    ui.CloseOverlay();ui.OpenLinkSettings();
                },null),0,8));
                head.Children.Add(Txt(manage?"导入自选":"一键导入",19,Ink,true));
                AtRow(grid,0,head);
                AtRow(grid,1,bar);
                var captions=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                captions.Children.Add(summary);note.Margin=new Thickness(0,4,0,0);captions.Children.Add(note);
                AtRow(grid,2,new Border{Background=B("#F2F6FF"),CornerRadius=new CornerRadius(8),Child=captions,Padding=new Thickness(12,0,12,0)});
                body.Margin=new Thickness(0,8,0,3);
                AtRow(grid,3,body);AtRow(grid,4,footer);
                if(!library)
                {
                    var commands=H();
                    Action<string,string,Action> add=(id,caption,act)=>commands.Children.Add(Spaced(Key(id,caption,act),0,7));
                    if(options.Files)add("ImportFiles","选文件",Files);
                    if(options.Paste)add("ImportClipboard","粘贴",Paste);
                    if(options.Batch)add("ImportBatch","读取列表",()=>Read(true));
                    if(options.Selection)add("ImportSelection","选中股票",()=>Read(false));
                    if(options.Region)add("ImportRegion","框选代码",CaptureRegion);
                    if(options.Batch || options.Selection || options.Region)
                    {
                        target=ui.ManualTarget();
                        source=Key("ImportSource","选择窗口",()=>Choose(null));source.MaxWidth=140;
                        Right(bar,source);
                        SetTarget();
                    }
                    bar.Children.Add(commands);
                }
                ui.OpenOverlay(grid,756,590);
                if(library)Review(null,"已保存");
                else if(initial!=null)Review(initial,title);
                else {
                    Input();
                    if(auto && target!=null && (options.Selection||options.Batch))Read(!options.Selection);
                }
            }
            void Input()
            {
                ++job;body.Children.Clear();footer.Children.Clear();excluded.Clear();
                Status("导入自选支持上千只股票，自动去重，原有名单会保留。",
                    options.Files?"支持拖入 TXT、CSV、XLSX、BLK 或 EBK 文件。读取窗口可能只有可见行。":"输入代码或股票名称，每行一个，也可用逗号或空格分隔。");
                var editor=new TextBox{AcceptsReturn=true,AcceptsTab=true,Name="ImportText",Padding=new Thickness(13,10,13,10),
                    TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    MaxLength=2000000,FontSize=14};
                var hint=Txt("在此输入或粘贴股票代码、名称或表格内容\n\n例如  600519，000001，300750",14,"#8394AC");
                hint.VerticalAlignment=VerticalAlignment.Top;hint.Margin=new Thickness(14,12,10,0);hint.IsHitTestVisible=false;
                var inside=new Grid();inside.Children.Add(editor);inside.Children.Add(hint);
                body.Children.Add(new Border{CornerRadius=new CornerRadius(7),BorderBrush=B("#D0DBEA"),BorderThickness=new Thickness(1),Child=inside});
                editor.TextChanged+=delegate {
                    hint.Visibility=Visible(editor.Text.Length==0);
                    if(editor.Text.Length!=0)job++;
                };
                var parse=Key("ImportParse","识别名单",()=>Parse(editor.Text,"输入内容"),"Primary");
                Right(footer,parse);
                if(ui.Real)Right(footer,Spaced(Key("OpenSingleStock","手动加重点股",()=>{ui.CloseOverlay();ui.Navigate(0);ui.ShowAdd();}),0,10));
                footer.Children.Add(Txt(ui.Real?"导入前可核对数量和每只股票。":"仅保存真实自选，模拟行情保持离线。",12,Muted));
            }
            void Files()
            {
                var d=new OpenFileDialog{Title="选择自选股或选股结果",Multiselect=true,
                    Filter="股票名单|*.txt;*.csv;*.tsv;*.blk;*.ebk;*.xlsx|所有文件|*.*"};
                if(d.ShowDialog(ui.Window)!=true)return;
                ReadFiles(d.FileNames);
            }
            internal void ReadFiles(string[] paths)
            {
                if(!options.Files || paths.Length==0)return;
                if(paths.Length>30){ Status("一次最多选择 30 个文件","请分批导入。",true);return;}
                Load("文件导入 · "+paths.Length+" 份",roster=>{
                    var combined=new ImportResult();
                    var seen=new HashSet<string>();
                    foreach(string path in paths){
                        var part=ImportParser.ReadFile(path,roster);
                        foreach(string symbol in part.Symbols)
                            if(seen.Add(symbol))combined.Symbols.Add(symbol);else combined.Duplicates++;
                        combined.Duplicates+=part.Duplicates;combined.Rejected+=part.Rejected;
                        combined.Examples.AddRange(part.Examples.Take(Math.Max(0,3-combined.Examples.Count)));
                    }
                    return combined;
                });
            }
            void Paste()
            {
                try{Parse(Clipboard.GetText(),"剪贴板");}
                catch(Exception){Status("暂时无法读取剪贴板","请稍后重试，或直接在输入框内粘贴。",true);}
            }
            void Parse(string raw,string description)
            {
                if(string.IsNullOrWhiteSpace(raw)){Status("没有可识别的内容","请先输入或复制股票代码。",true);return;}
                Load(description,m=>ImportParser.Parse(raw,m));
            }
            async void Load(string description,Func<IDictionary<string,string>,ImportResult> get)
            {
                var roster=ui.importRoster;
                if(result!=null){result=null;Input();}
                int n=++job;
                Status("正在核对股票名单…","完成后可检查结果并确认导入。");
                try{
                    var parsed=await Task.Run(()=>get(roster));
                    if(!Current(n))return;
                    if(parsed.Symbols.Count==0){Status("没有识别到沪深北 A 股",parsed.Rejected+" 项未识别，请检查代码或改用文件导入。",true);return;}
                    Review(parsed,description);
                }catch(Exception ex){if(Current(n))Status("读取失败，原名单未变",ex.GetBaseException().Message,true);}
            }
            async void Read(bool batch)
            {
                if(!LinkReader.IsValid(target)){Choose(()=>Read(batch));return;}
                int n=++job;
                var from=target;
                Status(batch?"正在读取可见列表…":"正在识别选中股票…","如看盘软件没有公开列表，可使用框选或文件导入。");
                try{
                    var reply=!batch && options.Method==3 ? LinkReader.Caption(from) :
                        await LinkReader.ReadAsync(from,batch,batch?4500:1700);
                    if(!Current(n)||target!=from)return;
                    if(string.IsNullOrWhiteSpace(reply.Text)){Status("没有读到股票代码",reply.Message,true);return;}
                    Parse(reply.Text,batch?"窗口可见行，可能不全":"选中的股票");
                }catch(Exception){if(Current(n))Status("无法读取窗口","请选择看盘窗口并确认列表可见。",true);}
            }
            async void CaptureRegion()
            {
                if(!LinkReader.IsValid(target)){Choose(CaptureRegion);return;}
                var from=target;
                int n=++job;
                try{
                    var text=await ui.SelectArea(from);
                    if(!Current(n))return;
                    if(string.IsNullOrEmpty(text)){Status("未识别到股票代码","请只框六位代码这一列，或改用文件导入。",true);return;}
                    Parse(text,"框选结果，请逐项核对");
                }catch(Exception ex){if(Current(n))Status("框选未完成",ex.GetBaseException().Message,true);}
            }
            void Review(ImportResult data,string description)
            {
                ++job;
                body.Children.Clear();footer.Children.Clear();excluded.Clear();page=0;
                rows=new StackPanel();
                result=data;origin=description;
                items=library?ui.prefs.Library.OrderBy(s=>s).ToArray():data.Symbols.ToArray();
                var pane=Sections(41,0);
                var filters=new DockPanel();
                search=new TextBox{ Name="ReviewSearch",Width=160,MaxLength=24,Padding=new Thickness(7,1,7,1),ToolTip="搜索名称或代码"};
                var field=new Border{Height=31,CornerRadius=new CornerRadius(6),BorderBrush=B("#D6E0EB"),BorderThickness=new Thickness(1),Child=search};
                previous=Key("ReviewPrev","‹ 上一页",()=>{page--;Render();},null);
                next=Key("ReviewNext","下一页 ›",()=>{page++;Render();},null);
                pageLabel=Txt("",13,Muted);
                Right(filters,H(previous,Spaced(pageLabel,5,5),next));
                filters.Children.Add(H(Txt("筛选",13,Muted),Spaced(field,9,9),Key("ClearReview","清空搜索",()=>search.Clear(),null)));
                search.TextChanged+=delegate {page=0;Render();};
                AtRow(pane,0,filters);AtRow(pane,1,new ScrollViewer{Content=rows});
                body.Children.Add(pane);
                if(library){
                    export=Key("ExportLibrary","导出代码",()=>ui.ExportLibrary(filtered));
                    export.ToolTip="导出当前筛选的所有页，可选市场前缀、六位代码或市场后缀";
                    copyCodes=Key("CopyLibrary","复制代码列",()=>{
                        try{
                            var codes=ExchangeList(filtered,1);
                            if(codes.Length==0)return;
                            Clipboard.SetText(string.Join("\r\n",codes));
                            Status("已复制 "+codes.Length.ToString("N0")+" 只股票的六位代码","每行一个，可粘贴至支持文本导入的看盘软件。请核对数量和市场。");
                        }catch(System.Runtime.InteropServices.ExternalException){
                            Status("剪贴板忙","请稍后再试，或选择导出代码。",true);
                        }
                    });
                    copyCodes.ToolTip="复制当前筛选的所有页，六位代码每行一个";
                    var clear=Key("ClearLibrary","清空名单",()=>{
                        if(MessageBox.Show(ui.Window,"清空导入的 "+ui.prefs.Library.Count+" 只股票？仅限导入自选的策略将等待新名单，重点列表不受影响。","确认清空导入自选",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                        if(ui.CommitLibrary(new HashSet<string>())){ui.CloseOverlay();ui.Say("导入自选已清空");}
                        else Status("无法保存，原名单未变","请检查磁盘空间。",true);
                    },null);
                    clear.IsEnabled=items.Length>0;
                    bar.Children.Add(H(export,Spaced(copyCodes,8),Spaced(clear,12)));
                    apply=Key("BrowseImports","查看行情",ui.BrowseImports,"Primary");
                    Right(footer,apply);
                    if(ui.Real)Right(footer,Spaced(Key("PoolRules","设置预警",()=>{ui.CloseOverlay();ui.OpenScanRules();}),0,8));
                }else{
                    apply=Key("ConfirmImport","确认导入",Confirm,"Primary");
                    Right(footer,apply);
                    Right(footer,Spaced(Key("ImportBack","重新输入",()=>{result=null;Input();}),0,8));
                }
                footer.Children.Add(Txt(library?"在高级模式的策略范围中，可开启「仅导入自选」。":
                    "追加至导入自选，按市场扫描间隔更新。",12,Muted));
                Render();
            }
            void Render()
            {
                rows.Children.Clear();
                var scroll=rows.Parent as ScrollViewer;
                if(scroll!=null)scroll.ScrollToTop();
                int count=ui.prefs.Library.Count;
                var term=search.Text.Trim();
                var list=items.Where(s=>!excluded.Contains(s) && (term.Length==0 || (s+ui.ImportName(s)).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
                int pages=Math.Max(1,(list.Length+24)/25);
                page=Math.Min(Math.Max(0,page),pages-1);
                previous.IsEnabled=page>0;next.IsEnabled=page+1<pages;
                pageLabel.Text=list.Length.ToString("N0")+" 只    "+(page+1)+" / "+pages;
                if(library){
                    filtered=list;
                    export.IsEnabled=copyCodes.IsEnabled=filtered.Length>0;
                    Status("已保存 "+count.ToString("N0")+" 只导入自选   ·   复制或导出当前结果 "+filtered.Length.ToString("N0")+" 只",
                        "包含所有筛选页。复制为六位代码，导出可选市场前缀或后缀。移出不会删除重点股。");
                    apply.IsEnabled=ui.Real && count>0;
                }else{
                    int added=items.Count(s=>!excluded.Contains(s)&&!ui.prefs.Library.Contains(s));
                    int existing=items.Length-excluded.Count-added;
                    Status(origin+"   ·   新增 "+added.ToString("N0")+"   ·   已有 "+existing.ToString("N0")+"   ·   重复 "+result.Duplicates+"   ·   未识别 "+result.Rejected,
                        result.Examples.Count>0?"未识别示例  "+string.Join("、",result.Examples.Take(3)):"确认后将导入所有未排除的股票，搜索只影响预览。");
                    apply.IsEnabled=added>0;apply.Content="确认导入 "+added.ToString("N0")+" 只";
                }
                if(list.Length==0)rows.Children.Add(Spaced(Txt("没有匹配的股票",14,Muted),10));
                foreach(string code in list.Skip(page*25).Take(25)){
                    var row=new DockPanel{Height=42,Margin=new Thickness(8,0,10,0)};
                    var remove=Key("OmitStock",library?"移出":"排除",()=>{
                        if(library){
                            var modified=new HashSet<string>(ui.prefs.Library);
                            modified.Remove(code);
                            if(!ui.CommitLibrary(modified)){Status("未能保存","请检查磁盘空间。",true);return;}
                        }
                        excluded.Add(code);Render();
                    },null);
                    remove.Foreground=B(Muted);Right(row,remove);
                    if(library && ui.Real){
                        bool watched=ui.Stocks.Any(s=>s.Symbol==code&&s.Watched);
                        var focus=Key("FocusStock",watched?"查看重点":"加重点",()=>{
                            if(!watched && ui.Stocks.Count>=Preferences.Capacity && ui.Stocks.All(s=>s.Symbol!=code)){
                                Status("重点列表已满","最多 50 只，导入自选的扫描不受影响。",true);return;}
                            ui.Track(new MarketRow{Code=code,Name=ui.ImportName(code)},true);
                        },null);
                        focus.Foreground=B(Blue);Right(row,Spaced(focus,0,9));
                    }else Right(row,Spaced(Txt(ui.prefs.Library.Contains(code)?"已在名单中":"待导入",13,ui.prefs.Library.Contains(code)?Muted:Blue),0,24));
                    var t=Txt(code.ToUpperInvariant(),13,Muted);t.Width=118;
                    row.Children.Add(t);row.Children.Add(Txt(ui.ImportName(code),14,Ink,true));
                    rows.Children.Add(new Border{Child=row,BorderBrush=B(Line),BorderThickness=new Thickness(0,0,0,1)});
                }
            }
            void Confirm()
            {
                var updated=new HashSet<string>(ui.prefs.Library);
                updated.UnionWith(items.Where(s=>!excluded.Contains(s)));
                int n=updated.Count-ui.prefs.Library.Count;
                if(n==0){Render();return;}
                if(!ui.CommitLibrary(updated)){Status("未保存，原有名单未变","请检查磁盘权限或名单是否超过一万只。",true);return;}
                if(ui.Real)ui.BrowseImports();else ui.CloseOverlay();
                ui.Say("新增 "+n.ToString("N0")+" 只，导入自选共 "+updated.Count.ToString("N0")+" 只"+(ui.Real?"":"，切换腾讯行情可查看"));
            }
        }
    }
}
