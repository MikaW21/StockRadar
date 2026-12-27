using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        string selectedGroup="";
        string GroupKey(Stock stock){return stock.Symbol??("sim-"+stock.Code);}
        string GroupOf(Stock stock)
        {
            string name;
            return prefs.View.Groups.TryGetValue(GroupKey(stock),out name)?name:"";
        }
        string[] GroupNames()
        {
            return Stocks.Where(s=>s.Watched).Select(GroupOf).Where(n=>n.Length>0).Distinct().OrderBy(n=>n).ToArray();
        }
        void ShowGroups()
        {
            var names=GroupNames();
            Menu(Btn("Groups"),new[]{"全部自选"}.Concat(names).Concat(new[]{"设置当前股票分组…"}).ToArray(),
                Array.IndexOf(names,selectedGroup)+1,i=>{
                    if(i>names.Length){ EditGroup(current);return; }
                    ListMode(false);
                    if(i>0)
                    {
                        selectedGroup=names[i-1];
                        current=Stocks.First(s=>s.Watched && GroupOf(s)==selectedGroup);
                        RenderQuotes();Status();
                    }
                },"自选分组");
        }
        internal void EditGroup(Stock stock)
        {
            var body=new StackPanel();
            var head=new DockPanel();
            Right(head,CloseKey());
            head.Children.Add(Txt(stock.Name+"  ·  自选分组",17,Ink,true));
            body.Children.Add(head);
            var edit=new TextBox{ Text=GroupOf(stock), MaxLength=8, Padding=new Thickness(9,0,9,0), Name="GroupName" };
            body.Children.Add(new Border {Height=36,Child=edit,Margin=new Thickness(0,16,0,6),
                BorderBrush=B("#CCD9EA"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6)});
            body.Children.Add(Txt("输入新组名或选择已有分组，留空可移出分组。",13,Muted));
            var choices=new WrapPanel{Margin=new Thickness(0,8,0,8)};
            foreach(string n in GroupNames())choices.Children.Add(Chip(n,n==edit.Text,()=>edit.Text=n));
            body.Children.Add(new ScrollViewer{Content=choices,MaxHeight=132});
            var apply=ActionButton(stock.Watched?"保存分组":"加入自选并保存",()=>{
                string name=edit.Text.Trim();
                if(name=="")prefs.View.Groups.Remove(GroupKey(stock));
                else { prefs.View.Groups[GroupKey(stock)]=name; stock.Watched=true; }
                if(!GroupNames().Contains(selectedGroup))selectedGroup="";
                CloseOverlay(); Save();
                if(page==0){RenderQuotes(); Status();}
                Say(name==""?"已移出分组":"已加入「"+name+"」");
            },"Primary");
            apply.Name="ApplyGroup";body.Children.Add(apply);
            var outer=new StackPanel{Children={body},VerticalAlignment=VerticalAlignment.Center};
            OpenOverlay(outer,430,235+Math.Min(110,GroupNames().Length*24));
            edit.Focus();edit.SelectAll();
        }
    }
}
