using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        internal static string StrategyTitle(MarketRule r)
        {
            if(!string.IsNullOrWhiteSpace(r.Title)) return r.Title;
            if(r.Kind=="combo") return "自定义组合";
            return Describe(r);
        }

        internal static MarketRule DuplicateRule(MarketRule rule)
        {
            var copy=Clone(rule);
            copy.ID=Guid.NewGuid().ToString("N");
            var name=StrategyTitle(rule);
            copy.Title=name.Substring(0,Math.Min(name.Length,20))+" 副本";
            copy.Enabled=false;
            return copy;
        }

        static TextBox StrategyInput(string value,string name,int len=10)
        {
            var field=new TextBox{Text=value??"",Name=name,MaxLength=len,MinWidth=46,Height=30,
                Padding=new Thickness(6,1,6,1),VerticalContentAlignment=VerticalAlignment.Center};
            field.GotKeyboardFocus+=delegate { field.SelectAll(); };
            return field;
        }
        static Border StrategyField(TextBox text,double width)
        {
            return new Border{Child=text,Width=width,Height=33,Background=Brushes.White,CornerRadius=new CornerRadius(6),
                BorderThickness=new Thickness(1),BorderBrush=B("#D2DDEE"),VerticalAlignment=VerticalAlignment.Center};
        }
        static StackPanel StrategyLine(string label,params UIElement[] items)
        {
            var key=Txt(label,13,Muted);
            key.Width=85;
            var box=H(key);
            box.MinHeight=43;
            foreach(var item in items) box.Children.Add(item);
            return box;
        }

        internal void EditCombination(MarketConfig draft,MarketRule rule,Action redraw)
        {
            if(rule==null && draft.Rules.Length>=24) { Say("最多可保留 24 条策略"); return; }
            var copy=rule==null ? new MarketRule {ID=Guid.NewGuid().ToString("N"),Kind="combo",Mode="all",Enabled=true,
                Title="组合策略 "+(draft.Rules.Count(r=>r.Kind=="combo")+1),Scope=boardNames[0],Hold=15,Cool=30} : Clone(rule);
            var rows=rule==null ? new[]{ConditionChoice.Items[0].Default(),ConditionChoice.Items[3].Default()} :
                ConditionChoice.Decode(copy.Combo);
            if(rows==null){Say("无法读取组合条件，请检查导入的数据");return;}
            EditStrategyWindow(copy,rows,rule==null?"新建组合策略":"编辑组合策略",delegate {
                if(rule==null) draft.Rules=draft.Rules.Concat(new[]{copy}).ToArray();
                else draft.Rules[Array.IndexOf(draft.Rules,rule)]=copy;
                redraw();
            });
        }
        internal void EditFilter(MarketRule rule,Action redraw)
        {
            var copy=Clone(rule);
            EditStrategyWindow(copy,null,"监控范围与时段",delegate {
                rule.Title=copy.Title;
                rule.Scope=copy.Scope;
                rule.Codes=copy.Codes;
                rule.ImportedOnly=copy.ImportedOnly;
                rule.Begin=copy.Begin;
                rule.End=copy.End;
                rule.SkipBJ=copy.SkipBJ;
                rule.SkipST=copy.SkipST;
                rule.Hold=copy.Hold;
                rule.Cool=copy.Cool;
                redraw();
            });
        }

        void EditStrategyWindow(MarketRule draft,ComboCondition[] conditions,string caption,Action save)
        {
            var panel=Sections(46,0,55);
            var head=new DockPanel();
            Right(head,CloseKey());
            head.Children.Add(Txt(caption,18,Ink,true));
            AtRow(panel,0,head);
            var body=new StackPanel();
            AtRow(panel,1,new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var name=StrategyInput(draft.Title,"ComboTitle",24);
            name.ToolTip="最多 24 个字";
            var titleHelp=draft.Kind=="combo"?"最多 24 个字":"留空将使用条件名称";
            body.Children.Add(StrategyLine("策略名称",StrategyField(name,264),Spaced(Txt(titleHelp,12,Muted),12)));
            var warning=Txt("",12,Red);
            warning.TextWrapping=TextWrapping.Wrap;
            Func<ComboCondition[]> readConditions=null;
            if(conditions!=null)
                readConditions=ConditionPanel(body,draft,conditions,warning);

            var boards=Pick(boardNames,Math.Max(0,Array.IndexOf(boardNames,draft.Scope)),i=>draft.Scope=boardNames[i]);
            boards.Name="ComboScope";
            var st=Switch("排除 ST",()=>draft.SkipST,on=>draft.SkipST=on,false);
            var bj=Switch("排除北交所",()=>draft.SkipBJ,on=>draft.SkipBJ=on,false);
            st.Name="ComboSkipST";bj.Name="ComboSkipBJ";
            body.Children.Add(StrategyLine("股票范围",boards,Spaced(Txt("排除 ST",13),22,3),st,Spaced(Txt("排除北交所",13),17,3),bj));
            var limit=Switch("仅导入自选",()=>draft.ImportedOnly,on=>draft.ImportedOnly=on,false);
            limit.Name="ImportedOnly";
            body.Children.Add(StrategyLine("仅导入自选",limit,Spaced(Txt("当前 "+prefs.Library.Count.ToString("N0")+" 只，随导入更新。与其他范围取交集。",12,Muted),10)));
            var codes=StrategyInput(draft.Codes,"ComboCodes",0);
            codes.ToolTip="多个六位代码可用逗号或空格隔开，最多 300 只";
            var watch=ActionButton("填入自选",delegate {
                var source=prefs.LiveStocks.Where(s=>s.Watched).Select(s=>s.Code).ToArray();
                if(source.Length==0) {warning.Text="真实行情自选列表为空";return;}
                codes.Text=string.Join(",",source); warning.Text="";
            },"Light");
            watch.Name="ComboWatch";watch.ToolTip="将当前腾讯行情自选股代码填入此处，之后不会自动更改";
            body.Children.Add(StrategyLine("指定代码",StrategyField(codes,260),Spaced(watch,8),Spaced(ActionButton("清空",()=>codes.Clear()),4)));
            var hint=Txt("留空扫描所选范围。可填入最多 300 只，代码之间用逗号分隔。",12,Muted);
            hint.Margin=new Thickness(85,0,0,4);
            body.Children.Add(hint);
            var start=StrategyInput(draft.Begin,"ComboStart",5);
            var end=StrategyInput(draft.End,"ComboEnd",5);
            var reset=ActionButton("全天",()=>{ start.Clear(); end.Clear(); },"Light");
            body.Children.Add(StrategyLine("监控时段",StrategyField(start,76),Spaced(Txt("至",13,Muted),8,8),StrategyField(end,76),
                Spaced(reset,10),Spaced(Txt("如 09:45 至 14:50，留空为全天",12,Muted),10)));
            var hold=StrategyInput(draft.Hold.ToString(),"ComboHold",3);
            var cool=StrategyInput(draft.Cool.ToString(),"ComboCool",4);
            body.Children.Add(StrategyLine("连续确认",StrategyField(hold,69),Spaced(Txt("秒",13,Muted),7),
                Spaced(Txt("冷却时间",13,Muted),26,10),StrategyField(cool,69),Spaced(Txt("分钟",13,Muted),7)));
            var note=Txt("停牌及无有效报价的股票不预警。时段按北京时间，午休自动跳过。",12,Muted);
            note.Margin=new Thickness(0,8,0,2);
            body.Children.Add(note);
            var footer=new DockPanel{Margin=new Thickness(0,9,0,0)};
            var accept=ActionButton("应用到草稿",delegate {
                string title=name.Text.Trim();
                if((draft.Kind=="combo" && title.Length==0)||title.Length>24) {warning.Text="请填写 1 至 24 个字的名称";return;}
                var normalized=ConditionChoice.Codes(codes.Text);
                if(normalized==null){warning.Text="请填入不超过 300 个六位代码，或将代码清空";return;}
                if(draft.SkipBJ && draft.Scope=="北交所"){warning.Text="已选北交所，不能同时排除北交所";return;}
                if(!ConditionChoice.ValidTimes(start.Text.Trim(),end.Text.Trim())) {
                    warning.Text="请填入有效的交易时段，如 09:30 至 15:00";return;
                }
                int h,c;
                if(!int.TryParse(hold.Text,out h)||h<0||h>600) {warning.Text="连续确认应为 0 至 600 秒";return;}
                if(!int.TryParse(cool.Text,out c)||c<0||c>1440) {warning.Text="冷却时间应为 0 至 1440 分钟";return;}
                if(readConditions!=null){
                    var rows=readConditions();
                    if(rows==null) return;
                    draft.Combo=new JavaScriptSerializer().Serialize(rows);
                }
                draft.Hold=h; draft.Cool=c; draft.Title=title;
                draft.Begin=start.Text.Trim(); draft.End=end.Text.Trim(); draft.Codes=normalized;
                CloseOverlay();
                save();
                Say("已更新草稿，点击「保存扫描设置」生效");
            },"Primary");
            accept.Name="ComboAccept";
            Right(footer,accept);
            Right(footer,Spaced(ActionButton("取消",CloseOverlay,"Light"),10,10));
            footer.Children.Add(warning);
            AtRow(panel,2,footer);
            OpenOverlay(panel,660,conditions!=null?650:490);
        }

        sealed class EditorCondition
        {
            internal ConditionChoice Choice;
            internal TextBox Days, Value;
            internal EditorCondition(ComboCondition c)
            {
                Choice=ConditionChoice.Items.First(o=>o.Kind==c.Kind);
                Days=StrategyInput(c.N.ToString(),"",3);
                Value=StrategyInput(c.Value.ToString("0.########",CultureInfo.InvariantCulture),"",16);
            }
        }

        Func<ComboCondition[]> ConditionPanel(StackPanel body,MarketRule rule,ComboCondition[] initial,TextBlock error)
        {
            var line=new DockPanel{Height=42};
            var box=new StackPanel();
            var choices=ConditionChoice.Items;
            var labels=choices.Select(o=>o.Label).ToArray();
            var rows=initial.Select(c=>new EditorCondition(c)).ToList();
            Action draw=null;
            var add=ActionButton("＋ 添加条件",delegate{
                rows.Add(new EditorCondition((choices.FirstOrDefault(o=>!rows.Any(r=>r.Choice==o))??choices[0]).Default()));
                draw();
            },"Light");
            add.Name="ComboAdd"; add.Foreground=B(Blue);
            Right(line,Spaced(add,0,14));
            var mode=Pick(new[]{"满足全部条件","满足任意条件"},rule.Mode=="all"?0:1,i=>rule.Mode=i==0?"all":"any");
            mode.Name="ComboMode";
            line.Children.Add(StrategyLine("匹配方式",mode));
            body.Children.Add(line);
            body.Children.Add(new Border{Background=B("#F4F8FF"),Padding=new Thickness(10,5,10,5),CornerRadius=new CornerRadius(8),
                Child=box,Margin=new Thickness(0,3,12,4)});
            var hint=Txt("均线和 MACD 以最新价暂估日线。上穿以昨日收盘为基准，累计量与此前完整交易日的均量比较。",12,Muted);
            hint.TextWrapping=TextWrapping.Wrap;
            hint.Margin=new Thickness(0,1,12,6);
            body.Children.Add(hint);
            draw=delegate {
                add.IsEnabled=rows.Count<8;
                error.Text="";
                // Detach reusable text inputs before reordering the expression.
                foreach(var field in box.Children.OfType<DockPanel>())
                    foreach(var item in ((StackPanel)field.Children[1]).Children.OfType<Border>()) item.Child=null;
                box.Children.Clear();
                for(int j=0;j<rows.Count;j++)
                {
                    int index=j;
                    var entry=rows[j];
                    var kind=entry.Choice;
                    var row=new DockPanel{Height=43};
                    var remove=ActionButton(Icon(Cross,Muted,15),()=>{rows.RemoveAt(index);draw();});
                    remove.ToolTip="删除此条件";
                    remove.Name="ComboDelete"+j;
                    remove.IsEnabled=rows.Count>1;
                    Right(row,remove);
                    var select=Pick(labels,Array.IndexOf(choices,kind),i=>{
                        if(entry.Choice==choices[i])return;
                        rows[index]=new EditorCondition(choices[i].Default());draw();
                    });
                    select.Name="ComboKind"+index;
                    select.Width=165;
                    var content=H(Spaced(Txt((index+1).ToString(),13,Muted),5,12),select);
                    if(kind.Days>0){
                        entry.Days.Name="ComboDays"+index;
                        content.Children.Add(Spaced(StrategyField(entry.Days,61),10,7));
                        content.Children.Add(Txt(kind.Kind=="volume"?"日均量 ×":"日",13,Muted));
                    }
                    if(kind.Unit!=""){
                        entry.Value.Name="ComboValue"+index;
                        content.Children.Add(Spaced(StrategyField(entry.Value,kind.Days>0?67:110),10,7));
                        content.Children.Add(Txt(kind.Unit,13,Muted));
                    }
                    if(kind.Kind=="macd")content.Children.Add(Spaced(Txt("12、26、9 日参数",12,Muted),12));
                    row.Children.Add(content);
                    box.Children.Add(row);
                }
            };
            draw();
            return delegate {
                var result=new List<ComboCondition>();
                for(int i=0;i<rows.Count;i++){
                    var link=rows[i];var o=link.Choice;
                    var c=o.Default();
                    int days; double limit;
                    if(o.Days>0){
                        if(!int.TryParse(link.Days.Text,out days)||days<o.MinDays||days>o.MaxDays){
                            error.Text="第 "+(i+1)+" 条的天数须为 "+o.MinDays+" 至 "+o.MaxDays; return null;
                        }
                        c.N=days;
                    }
                    if(o.Unit!=""){
                        if(!double.TryParse(link.Value.Text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture,out limit) || !(limit>=o.Min && limit<=o.Max)){
                            error.Text="第 "+(i+1)+" 条的数值须为 "+o.Min+" 至 "+o.Max; return null;
                        }
                        c.Value=limit;
                    }
                    result.Add(c);
                }
                return result.ToArray();
            };
        }
    }
}
