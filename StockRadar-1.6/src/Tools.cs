using System;
using System.Linq;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        Window mini, toast;
        Stock pinned;
        PriceChart miniChart;
        TextBlock miniName, miniPrice, miniState;
        SpeechSynthesizer speech;
        bool CanSpeak()
        {
            if (speech != null) return true;
            try
            {
                speech = new SpeechSynthesizer();
                var voice = speech.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "zh");
                if (voice == null) throw new InvalidOperationException();
                speech.SelectVoice(voice.VoiceInfo.Name);
                speech.SetOutputToDefaultAudioDevice();
                return true;
            }
            catch (Exception)
            {
                if (speech != null) speech.Dispose();
                speech = null;
                Say("未找到可用的中文语音，请检查 Windows 语音设置");
                return false;
            }
        }
        void Speak(Signal x)
        {
            if (!CanSpeak()) { prefs.Speech = false; return; }
            try { speech.SpeakAsyncCancelAll(); speech.SpeakAsync((Real ? "腾讯行情预警，" : "模拟预警，") + x.Stock.Name + "，" + x.Kind); }
            catch (InvalidOperationException) { Say("语音播报暂时不可用"); }
        }
        Window Tool(string title, int width, int height, UIElement content)
        {
            var w = new Window {
                Title = title, FontFamily = Window.FontFamily, FontSize = 14,
                ShowInTaskbar = false, Topmost = true, ShowActivated = false,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent,
                Width = width, Height = height, UseLayoutRounding = true,
                Content = new Border { Background = Brushes.White, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12), BorderBrush = B("#BBCADE"), Padding = new Thickness(15,10,15,12),
                    Child = content, Margin = new Thickness(6),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, Opacity = .15, ShadowDepth = 2 } }
            };
            TextOptions.SetTextRenderingMode(w,TextRenderingMode.Grayscale);
            return w;
        }
        Button CloseButton(Window owner)
        {
            var close = ActionButton(Icon(Cross,Muted,17),owner.Close);
            close.Padding = new Thickness(0); close.Width = 25; close.Height = 25;
            close.ToolTip = "关闭";
            DockPanel.SetDock(close,Dock.Right);
            return close;
        }
        internal void ShowMini(Stock stock)
        {
            if (!Stocks.Contains(stock) || !HasPrice(stock)) return;
            pinned = stock;
            if (mini == null)
            {
                var panel = new DockPanel();
                mini = Tool("StockRadar · " + ModeLabel,360,255,panel);
                var area = SystemParameters.WorkArea;
                mini.Left = area.Right - mini.Width - 12;
                mini.Top = area.Top + 18;
                var bar = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
                DockPanel.SetDock(bar,Dock.Top);
                bar.Children.Add(CloseButton(mini));
                var open = ActionButton("主窗口",()=>Locate(pinned));
                open.Padding = new Thickness(6,2,6,2); open.FontSize = 12; open.Foreground = B(Blue);
                DockPanel.SetDock(open,Dock.Right); bar.Children.Add(open);
                miniState = Txt("",12,Muted); bar.Children.Add(miniState);
                bar.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) {
                    if (e.LeftButton == MouseButtonState.Pressed) mini.DragMove();
                };
                panel.Children.Add(bar);
                var title = new DockPanel { Margin = new Thickness(0,7,0,7) };
                DockPanel.SetDock(title,Dock.Top);
                miniPrice = Txt("",17,Ink,true); DockPanel.SetDock(miniPrice,Dock.Right);
                miniName = Txt("",15,Ink,true);
                title.Children.Add(miniPrice); title.Children.Add(miniName);
                panel.Children.Add(title);
                miniChart = new PriceChart(); panel.Children.Add(miniChart);
                mini.Closed += delegate { mini = null; pinned = null; miniChart = null; PositionMarketPopup(); };
                ApplyMiniStyle();
            }
            UpdateMini();
            mini.Show();
            PositionMarketPopup();
            LoadHistory();
        }
        void UpdateMini()
        {
            if (mini == null || pinned == null) return;
            miniState.Text = "StockRadar  ·  模拟" + (paused ? "已暂停" : "行情");
            if (Real) miniState.Text = "腾讯  ·  " + StateFor(pinned,BeijingNow()) + "  " + pinned.QuoteTime.ToString("MM-dd HH:mm:ss");
            miniName.Text = pinned.Name;
            miniPrice.Text = pinned.Price.ToString("F2") + "   " + Pct(pinned.Change);
            miniPrice.Foreground = B(Sign(pinned.Change));
            if (Real) miniChart.UpdateLive(pinned.Samples,pinned.PreviousClose);
            else miniChart.Update(pinned.Points,pinned.PreviousClose);
            mini.Title = pinned.Name + " · " + ModeLabel;
        }
        void ShowToast(Signal x, int total)
        {
            if (toast != null) toast.Close();
            int index = KindIndex(x);
            var box = new StackPanel();
            var w = Tool("StockRadar · " + ModeLabel,392,175,box);
            toast = w;
            var area = SystemParameters.WorkArea;
            w.Top = area.Bottom - w.Height - 12;
            w.Left = area.Right - w.Width - 12;
            double scale=new[]{1.0,.90,1.18}[prefs.View.Size];
            ((Border)w.Content).LayoutTransform=new ScaleTransform(scale,scale);
            w.Width=Math.Ceiling(w.Width*scale);
            w.Height=Math.Ceiling(w.Height*scale);
            w.Left=prefs.View.Position%2==1 ? area.Left+12 : area.Right-w.Width-12;
            w.Top=prefs.View.Position>=2 ? area.Top+12 : area.Bottom-w.Height-12;
            var header = new DockPanel();
            header.Children.Add(CloseButton(w));
            header.Children.Add(Txt("StockRadar   /   " + (Real ? "腾讯行情预警    " : "模拟预警    ") + x.Time.ToString("HH:mm:ss") +
                (total > 1 ? "   共 " + total + " 条" : ""),12,Muted));
            box.Children.Add(header);
            var line = H(Emblem(index,30),Txt("  " + x.Stock.Name + "   ",16,Ink,true),
                Txt(x.Kind,14,tones[index],true),Txt("    " + x.Price.ToString("F2") + "   " + Pct(x.Change),14,Sign(x.Change),true));
            var content = new StackPanel();
            content.Children.Add(new Viewbox { Child = line, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, Height = 30 });
            var info = Txt(x.Detail,13,Muted); info.Margin = new Thickness(0,7,0,0);
            content.Children.Add(info);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(prefs.Seconds) };
            Action<int> perform = i => {
                if (i == 1) Locate(x.Stock);
                if (i == 2) CopyCode(x.Stock);
                if (i == 3) ShowMini(x.Stock);
                w.Close();
            };
            Button body = null;
            body = ActionButton(content, delegate {
                if (prefs.Action != 0) { perform(prefs.Action); return; }
                timer.Stop();
                var menu = new ContextMenu { PlacementTarget = body, FontFamily = Window.FontFamily, FontSize = 14 };
                for (int k = 1; k < clickActions.Length; k++)
                {
                    int action = k;
                    var item = new MenuItem { Header = clickActions[k], Padding = new Thickness(6) };
                    item.Click += delegate { if (w.IsVisible) perform(action); };
                    menu.Items.Add(item);
                }
                menu.Closed += delegate { if (w.IsVisible && !w.IsMouseOver) timer.Start(); };
                menu.IsOpen = true;
            });
            body.Padding = new Thickness(0,6,0,6); body.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            body.ToolTip = clickActions[prefs.Action];
            box.Children.Add(body);
            var actions = H();
            for (int i = 1; i < clickActions.Length; i++)
            {
                int op = i;
                var btn = ActionButton(new[] {"","查看行情","复制代码","迷你图"}[i],()=>perform(op),i == 1 ? "Primary":"Light");
                btn.Height = 30; btn.Width = 96;
                btn.Margin = new Thickness(0,3,10,0);
                actions.Children.Add(btn);
            }
            box.Children.Add(actions);
            w.MouseEnter += delegate { timer.Stop(); };
            w.MouseLeave += delegate { timer.Start(); };
            timer.Tick += delegate { w.Close(); };
            w.Closed += delegate { timer.Stop(); if (toast == w) toast = null; };
            PositionMarketPopup();
            w.Closed += delegate { PositionMarketPopup(); };
            w.Show();
            if (!w.IsMouseOver) timer.Start();
        }
        void CloseTools()
        {
            if (mini != null) mini.Close();
            if (toast != null) toast.Close();
            if (speech != null) { speech.SpeakAsyncCancelAll(); speech.Dispose(); }
        }
    }
}
