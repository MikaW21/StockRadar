using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        sealed class Row
        {
            public Border Border;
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            int col=0;
            foreach (var part in new[] { 1.22, 1.18, .95, 1.03, 1.05, .84 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(VisibleColumn(++col)?part:0, GridUnitType.Star) });
            foreach (UIElement child in grid.Children) child.Visibility=Visible(VisibleColumn(Grid.GetColumn(child)));
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        }
        bool VisibleColumn(int col)
        {
            return col==2 ? prefs.View.Trend : col==5 ? prefs.View.Speed : col!=6 || prefs.View.Ratio;
        }
        void HeaderLayout()
        {
            Columns(Find<Grid>("Columns"));
            foreach(var row in quotes.Values) Columns((Grid)row.Border.Child);
            if (!VisibleColumn(sort)) sort=-1;
            Headers();
        }
        void SetupQuotes()
        {
            var search = Find<TextBox>("Search");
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
        void Headers()
        {
            Grid header = Find<Grid>("Columns");
            header.Children.Clear();
            var titles = new[] { "", "股票", "分时走势", "最新价", "涨跌幅", "短时涨速", "量比" };
            for (int k = 1; k < titles.Length; k++)
            {
                int i = k;
                if(!VisibleColumn(i))continue;
                if (i < 3)
                {
                    var label = Txt(titles[i], 13, Muted);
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
                key.FontSize = 13;
                key.Foreground = B(sort == i ? Blue : Muted);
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
                BorderBrush = B(Line), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            row.Border.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs ev) {
                if (ev.Handled) return;
                current = s; Status(); RenderQuotes();
            };
            row.Border.MouseRightButtonUp += delegate { EditGroup(s); };
            row.Border.MouseEnter += delegate { if (current != s) row.Border.Background = B("#F6F9FD"); };
            row.Border.MouseLeave += delegate { if (current != s) row.Border.Background = Brushes.Transparent; };
            row.Star = ActionButton(null, () => Favorite(s));
            row.Star.Padding = new Thickness(0); row.Star.Width = 30; row.Star.Height = 32;
            Cell(g,0,row.Star);
            var stock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, ToolTip = s.Sector + "  ·  双击打开迷你行情" };
            row.Name = Txt(s.Name,15,Ink,true);
            row.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            stock.Children.Add(row.Name);
            var code = row.Code = Txt(s.Code,12,Muted);
            code.FontFamily = new FontFamily("Segoe UI");
            stock.Children.Add(code);
            stock.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs ev) {
                if (ev.ClickCount == 2) ShowMini(s);
            };
            Cell(g,1,stock);
            row.Line = new Sparkline { Height = 28, Margin = new Thickness(7,0,7,0), MaxWidth = 132 };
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
                Cell(g,column++,item);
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
            Btn("Groups").Content=WithIcon(null,string.IsNullOrEmpty(selectedGroup)?"分组":selectedGroup,Blue,true);
            Btn("Groups").Visibility=Visible(prefs.View.Advanced || GroupNames().Any());
            foreach (var b in new[] { Btn("Watched"), Btn("Universe") })
            {
                bool isAll = b == Btn("Universe");
                bool active = universe == isAll;
                b.Background = active ? B(Pale) : Brushes.Transparent;
                b.Foreground = B(active ? Blue : Muted);
                b.Content = isAll ? (Real ? "股票列表  " : "全部行情  ") + Stocks.Count : "自选股  " + count;
            }
            IEnumerable<Stock> items = Stocks.Where(s => (universe || s.Watched) &&
                (s.Code.Contains(query) || s.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Sector.Contains(query) || (Real && s.Symbol.Contains(query.ToLowerInvariant()))));
            if (selectedGroup!="" && query.Length==0)items=items.Where(s=>GroupOf(s)==selectedGroup);
            if (sort >= 3) items = items.OrderBy(s => {
                double val = sort == 3 ? s.Price : sort == 4 ? s.Change : sort == 5 ? s.Delta : s.VolumeRatio;
                return !HasPrice(s) || double.IsNaN(val) ? double.PositiveInfinity : (descending ? -val : val);
            });
            DateTime china = BeijingNow();
            var rows = Stack("Rows").Children;
            int n = 0;
            foreach (var s in items)
            {
                var r = quotes[s];
                if (n >= rows.Count || rows[n] != r.Border)
                {
                    if (rows.Contains(r.Border)) rows.Remove(r.Border);
                    rows.Insert(n,r.Border);
                }
                n++;
                StarButton(r.Star,s.Watched);
                r.Border.Background = s == current ? B("#EBF3FF") : r.Border.IsMouseOver ? B("#F6F9FD") : Brushes.Transparent;
                r.Name.Text = s.Name;
                bool stale = Real && (s.Unavailable || (LiveEngine.InSession(china) && !LiveEngine.Fresh(s,china)));
                r.Code.Text = s.Code + (stale && HasPrice(s) ? "  旧" : "");
                r.Code.Foreground = B(stale && HasPrice(s) ? "#AA6500" : Muted);
                r.Name.ToolTip = Real ? s.Name + "  ·  " + (HasPrice(s) ? s.QuoteTime.ToString("yyyy-MM-dd HH:mm:ss") : "暂无报价") : s.Sector;
                r.Price.Text = HasPrice(s) ? Number(s.Price) : "—";
                r.Price.Foreground = r.Change.Foreground = B(stale ? Muted : Sign(s.Change));
                r.Change.Text = HasPrice(s) ? Pct(s.Change) : "—";
                r.Speed.Text = double.IsNaN(s.Delta) ? "—" : Pct(s.Delta);
                r.Speed.Foreground = B(Sign(s.Delta));
                r.Ratio.Text = Number(s.VolumeRatio);
                r.Line.Update(s.Points,s.PreviousClose);
            }
            if (n < rows.Count) rows.RemoveRange(n, rows.Count - n);
            if (n == 0)
            {
                var empty = ActionButton(query.Length > 0 ? "没有找到匹配的股票，查看全部行情  ›" : "自选股为空，去全部行情点亮星标  ›", () => ListMode(true));
                if (Real && query.Length > 0) empty = ActionButton("列表中没有这只股票，按代码添加  ›", ShowAdd);
                empty.Margin = new Thickness(10,80,10,0); empty.Foreground = B(Blue);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                rows.Add(empty);
            }
            var focus = current;
            Label("StockName").Text = focus.Name;
            Label("StockName").ToolTip = focus.Name;
            Label("StockCode").Text = Real ? focus.Code : focus.Code + "  ·  " + focus.Sector;
            bool priced = HasPrice(focus);
            Label("Price").Text = priced ? Number(focus.Price) : "—";
            Label("Change").Text = !priced ? "" : (focus.Price-focus.PreviousClose).ToString("+0.00;-0.00;0.00") + "    " + Pct(focus.Change);
            Label("Price").Foreground = Label("Change").Foreground = B(Sign(focus.Change));
            Label("High").Text = "最高  " + (priced ? Number(focus.High) : "—");
            Label("Low").Text = "最低  " + (priced ? Number(focus.Low) : "—");
            Label("Prev").Text = "昨收  " + (priced ? Number(focus.PreviousClose) : "—");
            StarButton(Btn("FavDetail"), focus.Watched);
            Label("PlotHint").Visibility = Visible(!priced);
            Label("PlotHint").Text = fetching ? "正在获取腾讯行情…" : "暂无报价，可点击刷新重试";
            chart.Visibility = Visible(priced);
            Btn("Float").IsEnabled = priced;
            if (Real)
            {
                chart.UpdateLive(focus.Samples,focus.PreviousClose);
                LoadHistory();
            }
            else chart.Update(focus.Points,focus.PreviousClose);
        }
    }
}
