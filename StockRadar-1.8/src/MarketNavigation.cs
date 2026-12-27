using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        string marketSelected;
        internal ContextMenu activeMarketMenu;
        bool marketRedrawPending;
        void DismissMarketMenu()
        {
            marketRedrawPending=false;
            if(activeMarketMenu!=null)activeMarketMenu.IsOpen=false;
            activeMarketMenu=null;
        }
        Border marketSearchBox,marketBottom;
        Button marketClear,marketAlerts,marketHealthKey,marketSignalKey;
        TextBlock marketPlaceholder;
        Border DeskCard(UIElement content)
        {
            return new Border {Style=(Style)Window.FindResource("DeskCard"),Child=content};
        }
        string MarketColor(string color)
        {
            if(!Night)return color;
            if(color==Ink)return DeskInk;
            if(color==Muted || color=="#596D88")return DeskMuted;
            if(color==Blue)return DeskBlue;
            if(color==rising)return DeskTone(1);
            if(color==falling)return DeskTone(-1);
            if(color==Green)return "#33D7A0";
            return color;
        }
        void MarketButton(Button button)
        {
            button.Foreground=B(DeskInk);
            button.Background=B(Night?"#192A40":"#FFFFFF");
            button.BorderBrush=B(Night?"#334860":"#D7E0ED");
            button.Height=30;
        }
        Button MarketPick(string[] options,int chosen,Action<int> apply)
        {
            var b=Pick(options,chosen,apply);
            b.Content=WithIcon(null,options[chosen],DeskMuted,true);
            MarketButton(b);
            return b;
        }
        Button MarketChip(string text,bool on,Action action)
        {
            var b=Chip(text,on,action);
            b.Foreground=B(on?DeskBlue:DeskMuted);
            b.Background=on?B(DeskChosen):Brushes.Transparent;
            b.Padding=new Thickness(9,2,9,2);
            b.Height=29;
            return b;
        }
        void StyleMarketControls()
        {
            marketTitle.Foreground=B(DeskInk);
            marketHint.Foreground=marketFoot.Foreground=marketClear.Foreground=marketPlaceholder.Foreground=B(DeskMuted);
            marketSearch.Foreground=pageLabel.Foreground=B(DeskInk);
            marketSearch.CaretBrush=B(DeskBlue);
            marketSearchBox.Background=marketHeading.Background=B(Night?"#17263A":"#F5F8FC");
            marketSearchBox.BorderBrush=marketHeading.BorderBrush=marketBottom.BorderBrush=B(DeskLine);
            marketHealthKey.Content=WithIcon("M2,12 H7 L10,4 L14,20 L17,12 H22","行情状态",DeskBlue);
            marketSignalKey.Content=WithIcon("M3,4 H21 V20 H3 Z M11,11 H18 V17 H11 Z","信号小窗",DeskBlue);
            marketAlerts.Content=WithIcon(BellIcon,"弹窗设置",DeskBlue);
            foreach(var key in new[]{marketHealthKey,marketSignalKey,marketAlerts,scanPause})MarketButton(key);
            marketAlerts.Foreground=B(DeskBlue);
            scanRefresh.Height=30;
            previous.Foreground=next.Foreground=B(DeskInk);
            marketBody.Focusable=true;
            marketBody.FocusVisualStyle=null;
            marketSearch.ToolTip="按名称或代码筛选，按 ↓ 选中结果，Enter 看 K 线";
        }

        void MarketHighlight(Border line)
        {
            var item=line.Tag as MarketRow;
            bool selected=item!=null && marketSelected==item.Code;
            line.Background=B(selected?DeskChosen:line.IsMouseOver?DeskHover:"Transparent");
            line.BorderBrush=B(selected?DeskBlue:DeskLine);
        }
        void MarkMarket(string code,bool focus)
        {
            marketSelected=code;
            if(focus)marketBody.Focus();
            foreach(Border line in marketBody.Children.OfType<Border>())
            {
                MarketHighlight(line);
                if(focus && ((MarketRow)line.Tag).Code==code)line.BringIntoView();
            }
        }
        void MarketMenu(Grid anchor,MarketRow row)
        {
            if (row==null || !Real || !LinkOptions.ValidSymbol(row.Code))return;
            DismissMarketMenu();
            MarkMarket(row.Code,false);
            var menu=activeMarketMenu=new ContextMenu {PlacementTarget=anchor,Placement=PlacementMode.MousePoint,
                FontFamily=Window.FontFamily,FontSize=14,MinWidth=186};
            menu.Items.Add(new MenuItem{Header=row.Name+"   "+row.Code.ToUpperInvariant(),IsEnabled=false});
            Action<string,Action> add=(label,action)=>{
                var item=new MenuItem{Header=label,Padding=new Thickness(6,7,12,7)};
                item.Click+=delegate{ if(!closed && Real) action(); };
                menu.Items.Add(item);
            };
            add("查看 K 线",()=>ShowCandles(row));
            add("AI 解读",()=>OpenAiChart(row));
            add(Stocks.Any(s=>s.Symbol==row.Code && s.Watched)?"定位到自选":"加入自选并定位",()=>Track(row,true));
            menu.Items.Add(new Separator());
            add("复制六位代码",()=>CopyCode(new Stock{Code=row.Code.Substring(2)}));
            add("东方财富行情",()=>VisitQuote(row.Code,0));
            add("同花顺资料",()=>VisitQuote(row.Code,1));
            menu.Closed+=delegate {
                if(activeMarketMenu!=menu)return;
                activeMarketMenu=null;
                bool redraw=marketRedrawPending;
                marketRedrawPending=false;
                if(redraw && !closed && InMarket && Real)RenderMarket();
            };
            menu.IsOpen=true;
        }

        bool MarketTableKey(KeyEventArgs ev)
        {
            if(!InMarket || !Real || ev.Handled || Keyboard.Modifiers!=ModifierKeys.None ||
                Find<Grid>("AddDialog").IsVisible || Find<Grid>("Overlay").IsVisible)return false;
            bool search=ev.OriginalSource==marketSearch || marketSearch.IsKeyboardFocused;
            if(search && ev.Key!=Key.Down)return false;
            if(!search && ev.Key==Key.F5)
            {
                if(!paused && scanRefresh.IsEnabled)RefreshScan();
                ev.Handled=true;return true;
            }
            if(ev.Key==Key.PageUp || ev.Key==Key.PageDown)
            {
                if(ev.Key==Key.PageUp && previous.IsEnabled)ChangePage(-1);
                if(ev.Key==Key.PageDown && next.IsEnabled)ChangePage(1);
                ev.Handled=true;return true;
            }
            if(ev.Key!=Key.Up && ev.Key!=Key.Down && ev.Key!=Key.Enter && ev.Key!=Key.Home &&
                ev.Key!=Key.End && ev.Key!=Key.Escape)return false;
            if((Keyboard.FocusedElement is ButtonBase || ev.OriginalSource is ButtonBase) && ev.Key==Key.Enter)return false;
            var list=marketBody.Children.OfType<Border>().Select(b=>b.Tag as MarketRow).Where(r=>r!=null).ToList();
            if(ev.Key==Key.Escape) {MarkMarket(null,false);ev.Handled=true;return true;}
            if(list.Count==0 || findDelay.IsEnabled || !string.Equals(renderedQuery,ScanQuery(),StringComparison.Ordinal))return false;
            int at=list.FindIndex(x=>x.Code==marketSelected);
            if(ev.Key==Key.Enter)
            {
                if(at<0)return false;
                ShowCandles(list[at]);
            }
            else
            {
                int nextRow=search || ev.Key==Key.Home?0:ev.Key==Key.End?list.Count-1:
                    at<0?0:Math.Max(0,Math.Min(list.Count-1,at+(ev.Key==Key.Down?1:-1)));
                MarkMarket(list[nextRow].Code,true);
            }
            ev.Handled=true;return true;
        }
        string renderedQuery;
    }
}
