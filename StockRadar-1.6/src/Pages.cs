using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace StockRadar
{
    internal partial class Radar
    {
        readonly string[] clickActions = { "显示操作菜单", "定位到行情", "复制股票代码", "打开迷你行情" };
        readonly string[] rulesHelp = {
            "最近 5 次更新的累计涨幅达到设定值",
            "最近 5 次更新的累计跌幅达到设定值（填正数）",
            "量比达到设定倍数",
            "当前价相对昨收的涨幅达到设定值"
        };
        int filter;
        static readonly string[] tones = { Red, Green, "#8855CB", "#C47710" };
        static readonly string[] fills = { "#FEEEF0", "#E4F7F1", "#F3EDFF", "#FFF4DA" };
        static readonly string[] marks = {
            "M3,18 L10,11 14,15 21,6 M14,6 H21 V13",
            "M3,6 L10,13 14,9 21,18 M14,18 H21 V11",
            "M5,19 V13 M12,19 V5 M19,19 V9", "M4,17 H20 M12,21 V3 M5,10 L12,3 19,10" };
        static Border Emblem(int index, double size)
        {
            return new Border { Background = B(fills[index]), Width = size, Height = size, CornerRadius = new CornerRadius(8),
                VerticalAlignment = VerticalAlignment.Center, Child = Icon(marks[index],tones[index],size*.59) };
        }
        Button Switch(string name, Func<bool> read, Action<bool> write, bool autoSave=true)
        {
            var dot = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White, Margin = new Thickness(3) };
            var track = new Border { CornerRadius = new CornerRadius(11), Width = 40, Height = 22, Child = dot };
            Action updateSwitch = delegate {
                track.Background = B(read() ? Blue : "#C5D0E1");
                dot.HorizontalAlignment = read() ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            };
            var btn = ActionButton(track, delegate { write(!read()); updateSwitch(); if (autoSave) Save(); });
            btn.ToolTip = name; btn.Padding = new Thickness(4,5,4,5);
            System.Windows.Automation.AutomationProperties.SetName(btn,name);
            updateSwitch();
            return btn;
        }
        void Option(string name, string explanation, UIElement control, int icon = -1)
        {
            var row = new DockPanel { Margin = new Thickness(24,0,24,0), Height = icon >= 0 ? 89 : 70 };
            DockPanel.SetDock(control,Dock.Right);
            row.Children.Add(control);
            if (icon >= 0)
            {
                var box = Emblem(icon,41);
                box.Margin = new Thickness(0,0,16,0);
                row.Children.Add(box);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title=Txt(name,15,Ink,true);
            title.ToolTip=name;
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            text.Children.Add(title);
            var help = Txt(explanation,13,Muted);
            help.ToolTip=explanation;
            help.TextTrimming=TextTrimming.CharacterEllipsis;
            help.Margin = new Thickness(0,4,0,0);
            text.Children.Add(help);
            row.Children.Add(text);
            Stack("Body").Children.Add(new Border { BorderBrush = B(Line), BorderThickness = new Thickness(0,0,0,1), Child = row });
        }
        void Note(string text)
        {
            var note = Txt(text,13,Muted);
            note.Margin = new Thickness(24,20,24,18);
            note.TextWrapping = TextWrapping.Wrap;
            Stack("Body").Children.Add(note);
        }
        Button Choices(string[] items, Func<int> read, Action<int> write)
        {
            var btn = ActionButton(null,delegate{},"Light");
            Action paint = () => btn.Content = WithIcon(null,items[read()],Muted,true);
            btn.Click += delegate { Menu(btn,items,read(),i => { write(i); paint(); Save(); }); };
            paint();
            return btn;
        }
        void ShowSettings()
        {
            Label("PageDesc").Text = "更改自动保存到本机";
            if (ShowDesktopOptions()) return;
            Option("重点预警范围","仅影响重点股票。全市场扫描使用各条扫描策略指定的范围。",
                Choices(scopes,() => prefs.Scope,i => prefs.Scope = i));
            Option("桌面弹窗总开关","同时控制重点股票和全市场弹窗。关闭后仍会保留预警记录。",
                Switch("桌面弹窗总开关",()=>prefs.Popup,SetDesktopPopup));
            if (Real)
                Option("全市场弹窗","选择需要弹窗的扫描策略，可随时预览效果。",ActionButton("选择策略",OpenScanRules,"Light"));
            var secs = new[] { 5,10,15,30 };
            Option("弹窗停留时间","鼠标停在弹窗上时，倒计时暂停。",Choices(secs.Select(n => n+" 秒").ToArray(),
                () => Array.IndexOf(secs,prefs.Seconds), i => prefs.Seconds = secs[i]));
            Option("点击重点预警弹窗","全市场弹窗可直接查看 K 线或复制代码。",
                Choices(clickActions,()=>prefs.Action,i=>prefs.Action=i));
            Option("重点预警提示音","触发重点预警时播放系统提示音。",Switch("提示音",()=>prefs.Sound,on=>prefs.Sound=on));
            Option("重点预警语音播报","使用本机已安装的中文语音，播报股票名称与预警类型。",
                Switch("语音播报",()=>prefs.Speech,on=>prefs.Speech=on && CanSpeak()));
            Note("StockRadar 股市雷达  1.6    ·    " + ModeLabel + "\n\n重点列表采用腾讯报价。市场扫描整合 LiteStock 引擎，可选腾讯、自动或新浪，资金数据来自东方财富。切到模拟行情后停止联网扫描。");
        }
        void ShowRules()
        {
            Label("PageDesc").Text = ModeLabel + "  ·  修改仅对当前模式生效，自动保存";
            var reset = ActionButton("恢复默认策略", delegate {
                if (MessageBox.Show(Window,"恢复 4 条策略的默认阈值并全部开启？","恢复默认策略",MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                var defaults = Engine.DefaultRules();
                for (int i = 0; i < defaults.Count; i++)
                {
                    Rules[i].Threshold = defaults[i].Threshold; Rules[i].Enabled = true;
                }
                Save(); Navigate(1);
            },"Light");
            Stack("PageActions").Children.Add(reset);
            for (int k = 0; k < Rules.Count; k++)
            {
                var rule = Rules[k];
                double max = k == 3 ? 20 : 10;
                string range = "范围 0.1 至 " + max + rule.Unit;
                var field = new TextBox { Text = rule.Threshold.ToString("F1"), FontSize = 16, Width = 62,
                    TextAlignment = TextAlignment.Center, MaxLength = 6, ToolTip = range };
                Action commit = delegate {
                    double val;
                    if (double.TryParse(field.Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out val)
                        && val >= .1 && val <= max)
                    {
                        rule.Threshold = Math.Round(val,1,MidpointRounding.AwayFromZero); Save();
                    }
                    else Say("请输入有效数值，" + range);
                    field.Text = rule.Threshold.ToString("F1");
                };
                field.LostFocus += delegate { commit(); };
                field.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.Key == Key.Enter) { commit(); field.SelectAll(); e.Handled = true; }
                    if (e.Key == Key.Escape) { field.Text = rule.Threshold.ToString("F1"); field.SelectAll(); e.Handled = true; }
                };
                Func<int,Button> step = d => {
                    var button = ActionButton(d < 0 ? "−" : "+", delegate {
                        rule.Threshold = Math.Round(Math.Max(.1, Math.Min(max, rule.Threshold + d*.1)),1);
                        field.Text = rule.Threshold.ToString("F1"); Save();
                    });
                    button.FontSize = 18; button.Padding = new Thickness(0); button.Width = 34; button.Height = 32;
                    return button;
                };
                var edit = new Border { BorderBrush = B("#D9E3F2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                    Child = H(step(-1),field,step(1)) };
                var unit = Txt(rule.Unit,14,Muted); unit.Width = 55; unit.Margin = new Thickness(10,0,0,0);
                Option(rule.Name,rulesHelp[k],H(edit,unit,Switch(rule.Name,()=>rule.Enabled,on=>rule.Enabled=on)),k);
            }
            Note(Real ? "腾讯行情约每 "+prefs.View.Refresh+" 秒请求一次。短时涨速按最近 5 次有效报价变化计算。条件从不满足变为满足时触发，同一股票同一策略冷却 60 秒。\n\n首个快照、断线后首个报价、非交易时段及滞后超过 90 秒的报价不触发预警。分时图历史价格只用于展示。"
                : "模拟行情每 2 秒更新一次。条件从不满足变为满足时触发预警，同一股票的同一策略有 60 秒冷却时间。\n\n在「行情监控」中点击「模拟预警」可直接测试已启用的策略，不受冷却时间和预警范围限制。");
        }
        bool InScope(Stock stock)
        {
            return prefs.Scope == 2 ||
                ((prefs.Scope == 0 || prefs.Scope == 3) && stock == current) ||
                ((prefs.Scope == 1 || prefs.Scope == 3) && stock.Watched);
        }
        void Receive(List<Signal> hits, bool manual)
        {
            if (hits.Count == 0) return;
            alerts.InsertRange(0,hits);
            if (alerts.Count > 200) alerts.RemoveRange(200, alerts.Count - 200);
            RefreshAlerts();
            if (page == 2 && !showMarketEvents) RenderHistory();
            if (prefs.Popup) ShowToast(hits[0],hits.Count);
            else if (manual) Say(hits[0].Stock.Name + " · " + hits[0].Kind + " 已记录");
            if (prefs.Sound) System.Media.SystemSounds.Asterisk.Play();
            if (prefs.Speech) Speak(hits[0]);
        }
        int KindIndex(Signal x) { return Rules.FindIndex(rule => rule.Name == x.Kind); }
        Button Record(Signal x, bool compact)
        {
            int index = KindIndex(x);
            var row = new DockPanel { Height = compact ? 45 : 62, Margin = new Thickness(compact ? 3 : 20,0,compact ? 5 : 20,0) };
            var time = Txt(x.Time.ToString("HH:mm:ss"),13,Muted);
            time.FontFamily = new FontFamily("Segoe UI");
            DockPanel.SetDock(time,Dock.Right); row.Children.Add(time);
            var icon = Emblem(index,compact ? 28 : 34);
            icon.Margin = new Thickness(0,0,10,0); row.Children.Add(icon);
            var name = Txt(x.Stock.Name,14,Ink,true); name.Width = compact ? 78 : 95;
            name.TextTrimming = TextTrimming.CharacterEllipsis; row.Children.Add(name);
            if (!compact)
            {
                var code = Txt(x.Stock.Code,13,Muted); code.Width = 86; row.Children.Add(code);
            }
            var kind = Txt(x.Kind,13,tones[index]); kind.Width = compact ? 68 : 90; row.Children.Add(kind);
            if (!compact)
            {
                var price = Txt(x.Price.ToString("F2") + "    " + Pct(x.Change),14,Sign(x.Change),true);
                price.Width = 162; row.Children.Add(price);
                row.Children.Add(Txt(x.Detail,13,Muted));
            }
            else row.Children.Add(new Border());
            var btn = ActionButton(row,()=>Locate(x.Stock));
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new Thickness(0);
            btn.ToolTip = x.Detail + "\n触发价 " + x.Price.ToString("F2") + "  ·  点击定位到行情";
            return btn;
        }
        void RefreshAlerts()
        {
            var recent = Stack("Recent").Children;
            recent.Clear();
            foreach (var item in alerts.Take(5)) recent.Add(Record(item,true));
            Label("AlertCount").Text = alerts.Count.ToString();
            Stack("EmptyAlerts").Visibility = alerts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<ScrollViewer>("RecentScroll").ScrollToTop();
        }
        void ShowHistory()
        {
            var names = new[] { "全部类型" }.Concat(Rules.Select(r=>r.Name)).ToArray();
            var choose = Choices(names,()=>filter, i=>{ filter = i; RenderHistory(); Find<ScrollViewer>("BodyScroll").ScrollToTop(); });
            Stack("PageActions").Children.Add(choose);
            RenderHistory();
        }
        readonly Dictionary<Signal,Border> historyRows = new Dictionary<Signal,Border>();
        void RenderHistory()
        {
            Label("PageDesc").Text = ModeLabel + "  ·  本次运行保留最近 200 条，点击记录查看行情";
            var body = Stack("Body").Children;
            foreach (var expired in historyRows.Keys.Except(alerts).ToList()) historyRows.Remove(expired);
            body.Clear();
            foreach (var x in alerts.Where(entry=>filter==0 || KindIndex(entry)==filter-1))
            {
                if (!historyRows.ContainsKey(x))
                    historyRows[x] = new Border { BorderBrush = B(Line), BorderThickness = new Thickness(0,0,0,1), Child = Record(x,false) };
                body.Add(historyRows[x]);
            }
            if (body.Count == 0) Note(Real ? "还没有符合条件的腾讯行情预警。可在「预警策略」中查看触发条件。" : "还没有符合条件的预警。可以在「行情监控」中选择一只股票，点击「模拟预警」进行测试。");
        }
    }
}
