using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        internal bool deskCompare;
        int boardPage;
        internal readonly Stock[] boardStocks=new Stock[4];
        List<Stock> visibleList=new List<Stock>();
        sealed class BoardCell
        {
            internal Border Frame;
            internal TextBlock Name,Code,Last,Move,Stamp,Hint;
            internal PriceChart Graph;
        }
        readonly BoardCell[] cells=new BoardCell[4];
        void SetupBoard()
        {
            Bind("BoardBefore",()=>MoveBoard(-1));
            Bind("BoardAfter",()=>MoveBoard(1));
            for(int i=0;i<cells.Length;i++)
            {
                int pos=i;
                var cell=cells[i]=new BoardCell();
                var body=Sections(25,27,0,21);
                var head=new DockPanel();
                Right(head,cell.Code=Txt("",12,Muted));
                cell.Name=Txt("",14,Ink,true);
                cell.Name.TextTrimming=TextTrimming.CharacterEllipsis;
                head.Children.Add(cell.Name);
                var price=H(cell.Last=Txt("",19,Ink,true),Spaced(cell.Move=Txt("",13,Muted,true),10));
                cell.Last.FontFamily=cell.Move.FontFamily=cell.Code.FontFamily=new FontFamily("Segoe UI");
                AtRow(body,0,head);
                AtRow(body,1,new Viewbox{StretchDirection=StretchDirection.DownOnly,Child=price,HorizontalAlignment=HorizontalAlignment.Left});
                AtRow(body,2,cell.Graph=new PriceChart{Terminal=true,MiniPanel=true,Margin=new Thickness(0,4,0,3),ClipToBounds=true});
                AtRow(body,2,cell.Hint=Txt("",13));
                cell.Hint.HorizontalAlignment=HorizontalAlignment.Center;
                AtRow(body,3,cell.Stamp=Txt("",11));
                cell.Stamp.TextTrimming=TextTrimming.CharacterEllipsis;
                var frame=cell.Frame=new Border{CornerRadius=new CornerRadius(6),Margin=new Thickness(3),Padding=new Thickness(10,6,10,4),
                    BorderThickness=new Thickness(1),Child=body,Focusable=true,Name="BoardCell"+pos,Cursor=Cursors.Hand};
                frame.MouseLeftButtonDown+=(s,e)=>{
                    if(boardStocks[pos]==null)return;
                    frame.Focus();
                    SelectTile(pos,e.ClickCount==2);
                    e.Handled=true;
                };
                frame.KeyDown+=(s,e)=>{
                    if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None) {SelectTile(pos,true);e.Handled=true;}
                };
                frame.MouseEnter+=delegate {StyleTile(pos);};
                frame.MouseLeave+=delegate {StyleTile(pos);};
                Find<UniformGrid>("BoardTiles").Children.Add(frame);
            }
        }
        internal void SelectTile(int pos,bool open)
        {
            if(!deskCompare || page!=0 || pos<0 || pos>=4)return;
            var stock=boardStocks[pos];
            if(stock==null || !visibleList.Contains(stock))return;
            current=stock;
            if(open)ChooseBoard(false);
            else { Status();RenderQuotes();BringCurrent(); }
        }
        void ChooseBoard(bool compare)
        {
            if (deskCompare==compare)return;
            EndDeskRequest();
            deskCompare=compare;
            if (compare) { deskPeriod=-1; boardPage=0; }
            SetDeskPalette();
            RenderQuotes(); Status(); BringCurrent();
        }
        void MoveBoard(int step)
        {
            int dest=(boardPage+step)*4;
            if(!deskCompare || dest<0 || dest>=visibleList.Count)return;
            current=visibleList[dest];
            Status();RenderQuotes(); BringCurrent();
        }
        void StyleTile(int pos)
        {
            var s=boardStocks[pos];
            var frame=cells[pos].Frame;
            bool hot=s!=null && s==current;
            frame.Background=B(hot?(Night?"#162A44":"#F4F8FF"):frame.IsMouseOver&&s!=null?DeskHover:Night?"#111D2E":"#FFFFFF");
            frame.BorderBrush=B(hot?(Night?"#4D9DFF":"#3B79EC"):DeskLine);
        }
        void RefreshBoardPrice(Stock stock)
        {
            int n=Array.IndexOf(boardStocks,stock);
            if(n>=0 && stock!=null) UpdateTile(n);
        }
        void UpdateTile(int pos)
        {
            var t=cells[pos];
            var s=boardStocks[pos];
            var now=BeijingNow();
            StyleTile(pos);
            t.Frame.Focusable=s!=null;
            t.Frame.Cursor=s==null?Cursors.Arrow:Cursors.Hand;
            t.Hint.Foreground=t.Code.Foreground=t.Stamp.Foreground=B(DeskMuted);
            t.Name.Foreground=B(DeskInk);
            if(s==null)
            {
                t.Name.Text=t.Code.Text=t.Last.Text=t.Move.Text=t.Stamp.Text="";
                t.Graph.Visibility=Visibility.Collapsed;
                t.Hint.Text=visibleList.Count==0 && pos==0?"当前列表没有匹配股票":"空位";
                t.Hint.Visibility=Visibility.Visible;
                t.Frame.ToolTip=null;
                AutomationProperties.SetName(t.Frame,"空位");
                return;
            }
            bool priced=HasPrice(s);
            bool old=Real && (s.Unavailable || (LiveEngine.InSession(now) && !LiveEngine.Fresh(s,now)));
            t.Name.Text=s.Name;
            t.Code.Text=s.Code;
            t.Last.Text=priced?Number(s.Price):"—";
            t.Move.Text=priced?Pct(s.Change):"";
            t.Last.Foreground=t.Move.Foreground=B(old?DeskMuted:DeskTone(s.Change));
            t.Stamp.Text=Real?(!priced?"暂未收到报价":(old?"旧报价  ":LiveEngine.InSession(now)?"腾讯  ":"休市快照  ")+s.QuoteTime.ToString("MM-dd HH:mm:ss")):
                "模拟行情  "+update.ToString("HH:mm:ss");
            t.Stamp.ToolTip=t.Stamp.Text;
            if(old && priced) t.Stamp.Foreground=B(Night?"#FFC15D":"#A25A00");
            t.Graph.Visibility=Visible(priced);
            t.Hint.Visibility=Visible(!priced);
            t.Hint.Text="等待报价";
            t.Graph.Night=Night;
            t.Graph.MiniTone=t.Move.Foreground;
            t.Graph.SetColors(DeskTone(1),DeskTone(-1));
            if(Real)t.Graph.UpdateLive(s.Samples,s.PreviousClose);else t.Graph.Update(s.Points,s.PreviousClose);
            AutomationProperties.SetName(t.Frame,s.Name+" "+s.Code+" "+t.Move.Text);
        }
        void RenderDesk(List<Stock> items)
        {
            visibleList=items;
            Find<Grid>("DeskQuote").Visibility=Visible(!deskCompare);
            Find<Grid>("DeskBoard").Visibility=Visible(deskCompare);
            if(!deskCompare)
            {
                SyncInline();
                return;
            }
            int at=items.IndexOf(current);
            boardPage=at<0?0:at/4;
            int pages=Math.Max(1,(items.Count+3)/4);
            Label("BoardPage").Text=(boardPage+1)+" / "+pages;
            Btn("BoardBefore").IsEnabled=boardPage>0;
            Btn("BoardAfter").IsEnabled=boardPage+1<pages;
            for(int i=0;i<4;i++)
            {
                int index=boardPage*4+i;
                boardStocks[i]=index<items.Count?items[index]:null;
                UpdateTile(i);
            }
        }

        bool DeskKey(KeyEventArgs e)
        {
            if(!QuoteKeysEnabled || e.Handled || e.OriginalSource is TextBox || Keyboard.FocusedElement is TextBox)return false;
            var mods=Keyboard.Modifiers;
            if(mods==ModifierKeys.None && !deskCompare && deskPeriod>=0 && inlinePlot.IsVisible &&
                !(Keyboard.FocusedElement is GridSplitter) && inlinePlot.Inspect(e.Key)) {e.Handled=true;return true;}
            if(mods==ModifierKeys.Control && (e.Key==Key.D4 || e.Key==Key.NumPad4)) ChooseBoard(!deskCompare);
            else if(mods==ModifierKeys.None && e.Key==Key.F6){ ListMode(false); PickVisibleRow(0); }
            else if(mods==ModifierKeys.None && e.Key==Key.F5 && Real && scannerEnabled)
            {
                if(deskCompare)ChooseBoard(false);
                SelectPeriod(deskPeriod<0?0:-1);
            }
            else if(mods==ModifierKeys.None && deskCompare && (e.Key==Key.PageDown || e.Key==Key.PageUp))
                MoveBoard(e.Key==Key.PageUp?-1:1);
            else if(mods==ModifierKeys.None && deskCompare && e.Key==Key.Escape) ChooseBoard(false);
            else if((e.Key==Key.Space && (mods==ModifierKeys.None || mods==ModifierKeys.Shift) &&
                     !(Keyboard.FocusedElement is ButtonBase)) ||
                     (mods==ModifierKeys.None && (e.Key==Key.Up || e.Key==Key.Down) &&
                     !(Keyboard.FocusedElement is GridSplitter) && !(Keyboard.FocusedElement is ButtonBase)))
            {
                int at=visibleList.IndexOf(current);
                bool back=e.Key==Key.Up || mods==ModifierKeys.Shift;
                int next=at<0?0:at+(back?-1:1);
                if(next>=0 && next<visibleList.Count) PickVisibleRow(next);
            }
            else if(mods==ModifierKeys.None && ((e.Key>=Key.D0 && e.Key<=Key.D9) || (e.Key>=Key.NumPad0 && e.Key<=Key.NumPad9)))
            {
                var search=Find<TextBox>("Search");
                search.Focus();search.Text=((int)e.Key-(int)(e.Key>=Key.NumPad0?Key.NumPad0:Key.D0)).ToString();
                search.CaretIndex=1;
            }
            else return false;
            e.Handled=true;
            return true;
        }
    }
}
