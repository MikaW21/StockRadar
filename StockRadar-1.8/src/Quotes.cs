using System;
using System.Collections.Generic;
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
        sealed class Row
        {
            public Border Border;
            public Border Marker;
            public Button Star;
            public Sparkline Line;
            public TextBlock Name, Code, Price, Change, Speed, Ratio;
        }
        readonly Dictionary<Stock,Row> quotes = new Dictionary<Stock,Row>();
        bool all, descending = true;
        int sort = -1;
        static void Cell(Grid grid, int col, UIElement obj)
        {
            Grid.SetColumn(obj, col);
            grid.Children.Add(obj);
        }
        void Columns(Grid grid)
        {
            grid.ColumnDefinitions.Clear();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            int col=0;
            foreach (var part in new[] { 1.32, 1.10, 1.00, 1.10, 1.08, .74 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(VisibleColumn(++col)?part:0, GridUnitType.Star) });
            foreach (UIElement child in grid.Children) child.Visibility=Visible(VisibleColumn(Grid.GetColumn(child)));
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11) });
        }
        bool VisibleColumn(int col)
        {
            return col==2 ? prefs.View.Trend : col==5 ? prefs.View.Speed && lineMode>0 :
                col!=6 || (prefs.View.Ratio && lineMode>1);
        }
        void HeaderLayout()
        {
            Columns(Find<Grid>("Columns"));
            foreach(var row in quotes.Values)
            {
                Columns((Grid)row.Border.Child);
                row.Marker.Visibility = Visible(row.Border.Tag == current);
            }
            if (!VisibleColumn(sort)) sort=-1;
            Headers();
        }
        void SetupQuotes()
        {
            Bind("HomeAi",OpenDeskAi);
            Bind("HomeOfficial",() => { if (Real && current.Symbol != null) ShowOfficial(Btn("HomeOfficial"),current.Symbol); });
            Bind("HomeRules",() => Navigate(1));
            foreach (var action in new[] { "HomeAi","HomeK","HomeOfficial","Copy","FavDetail","RemoveStock" })
            {
                var button = Btn(action);
                System.Windows.Automation.AutomationProperties.SetName(button,Convert.ToString(button.ToolTip));
            }
            var search = Find<TextBox>("Search");
            search.ToolTipOpening += delegate {
                search.ToolTip=(Real?"在重点列表内搜索，查询新代码可用一键导入。":"在全部模拟股票中搜索。")
                    +"\nCtrl + F 定位搜索框，按 Enter 或 ↓ 选择首条结果。";
            };
            search.PreviewKeyDown += delegate(object sender, KeyEventArgs ev) {
                if ((ev.Key == Key.Enter || ev.Key == Key.Down) && Keyboard.Modifiers == ModifierKeys.None && QuoteKeysEnabled)
                    ev.Handled = PickVisibleRow(0);
            };
            search.TextChanged += delegate {
                bool empty = search.Text.Length == 0;
                Label("Hint").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                Btn("ClearSearch").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                RenderQuotes(); Find<ScrollViewer>("QuotesScroll").ScrollToTop();
            };
            Bind("ClearSearch", search.Clear);
            Bind("Universe", () => ListMode(true));
            Bind("Groups",ShowGroups);
            Bind("Watched", () => ListMode(false));
            foreach (var s in engine.Stocks.Concat(prefs.LiveStocks)) quotes.Add(s, MakeRow(s));
            all = !current.Watched;
            var header = Find<Grid>("Columns");
            Columns(header);
            var sv = Find<ScrollViewer>("QuotesScroll");
            sv.ScrollChanged += delegate {
                header.Margin = new Thickness(0,0,Math.Max(0, sv.ActualWidth - sv.ViewportWidth),0);
                if (Real) LoadHistory();
            };
            Headers();
        }
        bool QuoteKeysEnabled
        {
            get { return page==0 && !Find<Grid>("Overlay").IsVisible && !Find<Grid>("AddDialog").IsVisible; }
        }
        bool PickVisibleRow(int position)
        {
            var rows = Stack("Rows").Children;
            if (position < 0 || position >= rows.Count) return false;
            var border = rows[position] as Border;
            if (border == null || !(border.Tag is Stock)) return false;
            current = (Stock)border.Tag;
            Status();
            RenderQuotes();
            border.Focus();
            border.BringIntoView();
            return true;
        }
        void Headers()
        {
            Grid header = Find<Grid>("Columns");
            header.Children.Clear();
            var titles = new[] { "", "股票", "分时走势", "最新价", "涨跌幅", "涨速", "量比" };
            for (int k = 1; k < titles.Length; k++)
            {
                int i = k;
                if(!VisibleColumn(i))continue;
                if (i < 3)
                {
                    var label = Txt(titles[i], 12, DeskMuted);
                    if (i == 2) label.HorizontalAlignment = HorizontalAlignment.Center;
                    Cell(header, i, label); continue;
                }
                var key = ActionButton(titles[i] + (sort != i ? " ↕" : descending ? " ↓" : " ↑"), () => {
                    if (sort != i) { sort = i; descending = true; }
                    else if (descending) descending = false;
                    else sort = -1;
                    Headers(); RenderQuotes(); Find<ScrollViewer>("QuotesScroll").ScrollToTop();
                });
                key.Padding = new Thickness(0,0,1,0);
                key.HorizontalContentAlignment = HorizontalAlignment.Right;
                key.FontSize = 12;
                key.Foreground = B(sort == i ? DeskBlue : DeskMuted);
                key.ToolTip = (i == 5 ? "最近 5 次更新的涨跌幅。未积累足够的有效报价时显示横线。 " : "") + "点击切换降序、升序、原始顺序";
                Cell(header,i,key);
            }
        }
        void ListMode(bool universe)
        {
            selectedGroup="";
            all = universe; Find<TextBox>("Search").Clear();
            RenderQuotes(); Find<ScrollViewer>("QuotesScroll").ScrollToTop();
        }
        static void StarButton(Button button, bool on)
        {
            if (button.Tag is bool && (bool)button.Tag == on) return;
            button.Content = Icon(Star, on ? "#F3B332" : "#93A4BC",18,on);
            button.Tag = on;
            button.ToolTip = on ? "移出自选股" : "加入自选股";
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
        }
        void Favorite(Stock s)
        {
            s.Watched = !s.Watched;
            if(!GroupNames().Contains(selectedGroup)) selectedGroup="";
            Say(s.Name + (s.Watched ? " 已加入自选股" : " 已移出自选股"));
            Save(); Status(); RenderQuotes();
        }
        internal void Locate(Stock s)
        {
            if (!Stocks.Contains(s)) s = Stocks.FirstOrDefault(o=>o.Code == s.Code);
            if (s == null) { Say("该股票已移出列表，请重新添加"); return; }
            current = s;
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            if(prefs.Custom){Window.Show(); Window.Activate();} else RestoreDesktop();
            Navigate(0);
            ListMode(!s.Watched);
            Window.UpdateLayout();
            quotes[s].Border.BringIntoView();
        }
        Row MakeRow(Stock s)
        {
            var g = new Grid();
            Columns(g);
            var row = new Row();
            row.Border = new Border { Tag = s, Child = g, Height = 54, BorderThickness = new Thickness(0,0,0,1),
                BorderBrush = B(DeskLine), Cursor = Cursors.Hand, Background = Brushes.Transparent, Focusable = true };
            row.Marker = new Border { Width=3, Height=30, HorizontalAlignment=HorizontalAlignment.Left, Background=B(DeskBlue),
                CornerRadius=new CornerRadius(0,2,2,0),IsHitTestVisible=false };
            Cell(g,0,row.Marker);
            row.Border.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs ev) {
                if (ev.Handled) return;
                row.Border.Focus();
                current = s; Status(); RenderQuotes();
            };
            row.Border.KeyDown += delegate(object sender, KeyEventArgs ev) {
                if (ev.Handled || !row.Border.IsKeyboardFocused || Keyboard.Modifiers != ModifierKeys.None || !QuoteKeysEnabled) return;
                if (ev.Key == Key.Up || ev.Key == Key.Down)
                {
                    int at = Stack("Rows").Children.IndexOf(row.Border);
                    ev.Handled = PickVisibleRow(at + (ev.Key == Key.Up ? -1 : 1));
                }
                if (ev.Key == Key.Enter)
                {
                    if (Real && scannerEnabled)
                        ShowCandles(new MarketRow { Code=s.Symbol, Name=s.Name, Price=s.Price, Change=s.Change,
                            At=HasPrice(s) ? s.QuoteTime.ToString("yyyy-MM-dd HH:mm:ss") : "" },Math.Max(0,deskPeriod));
                    else if (HasPrice(s)) ShowMini(s);
                    ev.Handled = true;
                }
            };
            row.Border.MouseRightButtonUp += delegate { EditGroup(s); };
            row.Border.MouseEnter += delegate { if (current != s) row.Border.Background = B(DeskHover); };
            row.Border.MouseLeave += delegate { if (current != s) row.Border.Background = Brushes.Transparent; };
            row.Star = ActionButton(null, () => Favorite(s));
            row.Star.Padding = new Thickness(0); row.Star.Width = 30; row.Star.Height = 32;
            Cell(g,0,row.Star);
            var stock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, ToolTip = "上下键切换股票，双击名称打开迷你行情，右键分组" };
            row.Name = Txt(s.Name,15,DeskInk,true);
            row.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            stock.Children.Add(row.Name);
            var code = row.Code = Txt(s.Code,12,DeskMuted);
            code.FontFamily = new FontFamily("Segoe UI");
            stock.Children.Add(code);
            stock.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs ev) {
                if (ev.ClickCount == 2) ShowMini(s);
            };
            Cell(g,1,stock);
            row.Line = new Sparkline { Height = 30, Margin = new Thickness(6,0,6,0), MaxWidth = 148 };
            Cell(g,2,row.Line);
            row.Price = Txt(""); row.Change = Txt(""); row.Speed = Txt(""); row.Ratio = Txt("");
            int column = 3;
            foreach(var item in new[] { row.Price, row.Change, row.Speed, row.Ratio })
            {
                item.FontFamily = new FontFamily("Segoe UI");
                item.FontSize = 16;
                item.FontWeight = FontWeights.SemiBold;
                item.HorizontalAlignment = HorizontalAlignment.Right;
                item.Margin = new Thickness(0,0,3,0);
                Cell(g,column++,new Viewbox { Child=item, StretchDirection=StretchDirection.DownOnly,
                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Center });
            }
            Columns(g);
            FormatRow(row);
            return row;
        }
        static string Number(double value)
        {
            return double.IsNaN(value) ? "—" : value.ToString("F2");
        }
        static bool HasPrice(Stock s) { return s.Symbol == null || s.QuoteTime != DateTime.MinValue; }

        void RenderQuotes()
        {
            string query = Find<TextBox>("Search").Text.Trim();
            bool universe = all || query.Length > 0;
            int count = Stocks.Count(s => s.Watched);
            var groups = Btn("Groups");
            string groupName = string.IsNullOrEmpty(selectedGroup) ? "分组" : selectedGroup;
            if (!Equals(groups.Tag,groupName))
            {
                var box = new DockPanel();
                Right(box,Spaced(Icon(Arrow,DeskBlue,14),4));
                var label = Txt(groupName,13,DeskBlue);
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                box.Children.Add(label);
                groups.Content = box;
                groups.Tag = groupName;
                groups.ToolTip = groupName + " · 筛选和管理自选分组";
            }
            Btn("Groups").Visibility=Visible(prefs.View.Advanced || GroupNames().Any());
            foreach (var b in new[] { Btn("Watched"), Btn("Universe") })
            {
                bool isAll = b == Btn("Universe");
                bool active = universe == isAll;
                b.Background = active ? B(DeskChosen) : Brushes.Transparent;
                b.Foreground = B(active ? DeskBlue : DeskMuted);
                b.Content = isAll ? "全部  "+Stocks.Count : "自选  "+count;
            }
            IEnumerable<Stock> items = Stocks.Where(s => (universe || s.Watched) &&
                (s.Code.Contains(query) || s.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Sector.Contains(query) || (Real && s.Symbol.Contains(query.ToLowerInvariant()))));
            if (selectedGroup!="" && query.Length==0)items=items.Where(s=>GroupOf(s)==selectedGroup);
            if (sort >= 3) items = items.OrderBy(s => {
                double val = sort == 3 ? s.Price : sort == 4 ? s.Change : sort == 5 ? s.Delta : s.VolumeRatio;
                return !HasPrice(s) || double.IsNaN(val) ? double.PositiveInfinity : (descending ? -val : val);
            });
            var displayed=items.ToList();
            // A comparison always names a visible security. In single view a
            // second click on the same star should be able to undo its removal.
            if (deskCompare && displayed.Count>0 && !displayed.Contains(current))
            {
                current=displayed[0]; Status();
            }
            FollowAiSelection(current);
            DateTime china = BeijingNow();
            var rows = Stack("Rows").Children;
            int n = 0, up = 0, flat = 0, down = 0;
            bool inSession = Real && LiveEngine.InSession(china);
            foreach (var s in displayed)
            {
                var r = quotes[s];
                if (n >= rows.Count || rows[n] != r.Border)
                {
                    if (rows.Contains(r.Border)) rows.Remove(r.Border);
                    rows.Insert(n,r.Border);
                }
                n++;
                StarButton(r.Star,s.Watched);
                r.Marker.Visibility = Visible(s == current);
                KeyboardNavigation.SetIsTabStop(r.Border,s == current || n == 1);
                r.Border.Background = B(DeskRowColor(s,r.Border.IsMouseOver));
                r.Name.Text = s.Name;
                bool stale = Real && (s.Unavailable || (inSession && !LiveEngine.Fresh(s,china)));
                if (!stale && HasPrice(s) && !double.IsNaN(s.Change))
                {
                    if (s.Change >= .005) up++;
                    else if (s.Change <= -.005) down++;
                    else flat++;
                }
                r.Code.Text = s.Code + (stale && HasPrice(s) ? "  旧" : "");
                r.Code.Foreground = B(stale && HasPrice(s) ? (Night?"#EBB25B":"#AA6500") : DeskMuted);
                r.Name.ToolTip = (Real ? s.Name + "  ·  " + (HasPrice(s) ? s.QuoteTime.ToString("yyyy-MM-dd HH:mm:ss") : "暂无报价") : s.Sector)
                    + "\n上下键切换股票，双击名称打开迷你行情，右键分组";
                r.Price.Text = HasPrice(s) ? Number(s.Price) : "—";
                r.Price.Foreground = r.Change.Foreground = B(stale ? DeskMuted : DeskTone(s.Change));
                r.Change.Text = HasPrice(s) ? Pct(s.Change) : "—";
                r.Speed.Text = double.IsNaN(s.Delta) ? "—" : Pct(s.Delta);
                r.Speed.Foreground = B(stale ? DeskMuted : DeskTone(s.Delta));
                r.Ratio.Text = Number(s.VolumeRatio);
                r.Ratio.Foreground = B(stale ? DeskMuted : DeskInk);
                r.Line.Opacity = stale ? .5 : 1;
                r.Line.Tone=((SolidColorBrush)r.Price.Foreground).Color;
                r.Line.Update(s.Points,s.PreviousClose);
            }
            if (n < rows.Count) rows.RemoveRange(n, rows.Count - n);
            if (n == 0)
            {
                var empty = ActionButton(query.Length > 0 ? "没有找到匹配的股票，查看全部行情  ›" : "自选股为空，去全部行情点亮星标  ›", () => ListMode(true));
                if (Real && query.Length > 0) empty = ActionButton("列表中没有这只股票，按代码添加  ›", ShowAdd);
                empty.Margin = new Thickness(10,80,10,0); empty.Foreground = B(DeskBlue);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                rows.Add(empty);
            }
            UpdateBreadth(n,up,flat,down);
            var focus = current;
            Btn("HomeOfficial").Visibility = Visible(Real && focus.Symbol != null);
            Btn("HomeRules").Visibility = Visible(Real);
            Label("StockName").Text = focus.Name;
            Label("StockName").ToolTip = focus.Name;
            Label("StockCode").Text = Real ? focus.Code : focus.Code + "  ·  " + focus.Sector;
            bool priced = HasPrice(focus);
            Label("Price").Text = priced ? Number(focus.Price) : "—";
            Label("Change").Text = !priced ? "" : (focus.Price-focus.PreviousClose).ToString("+0.00;-0.00;0.00");
            Label("DeskPercent").Text=priced ? Pct(focus.Change) : "";
            bool expired = Real && (focus.Unavailable || (inSession && !LiveEngine.Fresh(focus,china)));
            Label("Price").Foreground = Label("Change").Foreground = Label("DeskPercent").Foreground = B(expired ? DeskMuted : DeskTone(focus.Change));
            Label("High").Text = priced && focus.High>0 ? Number(focus.High) : "—";
            Label("Low").Text = priced && focus.Low>0 ? Number(focus.Low) : "—";
            Label("High").Foreground=B(expired || !priced || focus.High<=0?DeskMuted:DeskTone(focus.High-focus.PreviousClose));
            Label("Low").Foreground=B(expired || !priced || focus.Low<=0?DeskMuted:DeskTone(focus.Low-focus.PreviousClose));
            Label("Prev").Text = priced ? Number(focus.PreviousClose) : "—";
            Label("Amplitude").Text=priced && focus.Low>0 && focus.High>=focus.Low && focus.PreviousClose>0?
                Number((focus.High-focus.Low)*100/focus.PreviousClose)+"%":"—";
            Label("DeskRatio").Text=priced?Number(focus.VolumeRatio):"—";
            Label("StockCode").ToolTip=focus.Name+"  "+(focus.Symbol??focus.Code).ToUpperInvariant();
            SizeDesk();
            StarButton(Btn("FavDetail"), focus.Watched);
            Label("PlotHint").Visibility = Visible(!priced);
            Label("PlotHint").Text = fetching ? "正在获取腾讯行情…" : "暂无报价，可点击刷新重试";
            chart.Visibility = Visible(priced);
            Btn("Float").IsEnabled = priced;
            RenderDesk(displayed);
            if (Real)
            {
                chart.UpdateLive(focus.Samples,focus.PreviousClose);
                LoadHistory();
            }
            else chart.Update(focus.Points,focus.PreviousClose);
        }
        void UpdateBreadth(int total,int up,int flat,int down)
        {
            int known = up + flat + down;
            Label("QuoteTotal").Text = "列表 " + total + " 只" + (known < total ? "  ·  有效 " + known + " 只" : "");
            Label("GainCount").Text = "涨 " + up;
            Label("EvenCount").Text = "平 " + flat;
            Label("LossCount").Text = "跌 " + down;
            Label("GainCount").Foreground = Find<Border>("GainBar").Background = B(DeskTone(1));
            Label("LossCount").Foreground = Find<Border>("LossBar").Background = B(DeskTone(-1));
            var strip = Find<Grid>("BreadthBar");
            Find<Border>("GainBar").Visibility = Visible(up > 0);
            Find<Border>("EvenBar").Visibility = Visible(flat > 0);
            Find<Border>("LossBar").Visibility = Visible(down > 0);
            strip.ColumnDefinitions[0].Width = new GridLength(up,GridUnitType.Star);
            strip.ColumnDefinitions[1].Width = new GridLength(flat,GridUnitType.Star);
            strip.ColumnDefinitions[2].Width = new GridLength(down,GridUnitType.Star);
            Find<Border>("Breadth").ToolTip = "当前列表的涨平跌分布。缺失或已标为旧报价的股票不参与统计。";
        }
    }
}
