using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        static readonly string[] noticeLevels={"普通","重要","紧急"};
        static readonly string[] noticeClicks={"查看 K 线","复制代码","加自选并查看","查看市场信号"};

        static string NoticeSummary(MarketRule rule)
        {
            var settings=NoticeOptions.Read(rule.Notice);
            var parts=new List<string>();
            if (settings.Level>0) parts.Add(noticeLevels[settings.Level]);
            if (settings.Sound) parts.Add("提示音");
            if (settings.Speech) parts.Add("语音");
            if (settings.Frequency!=0) parts.Add(new[]{"","本次一次","每日一次",settings.Minutes+" 分钟"}[settings.Frequency]);
            return string.Join(" · ",parts);
        }

        Button NoticePick(string id,string[] labels,int current,Action<int> changed)
        {
            var b=ActionButton(null,delegate{},"Light");
            b.Name=id;
            Action refresh=()=>b.Content=WithIcon(null,labels[current],Ink,true);
            b.Click+=delegate { Menu(b,labels,current,i=>{current=i;changed(i);refresh();}); };
            refresh();
            return b;
        }

        static Border NoticeLine(string label,FrameworkElement right)
        {
            var row=new DockPanel{Height=46};
            right.VerticalAlignment=VerticalAlignment.Center;
            Right(row,right);
            row.Children.Add(Txt(label,14,Ink,true));
            return new Border{BorderBrush=B(Line),BorderThickness=new Thickness(0,0,0,1),Child=row,Margin=new Thickness(0,0,10,0)};
        }

        static Border NoticeNumber(TextBox entry)
        {
            entry.MinWidth=54; entry.MaxLength=4;
            entry.TextAlignment=TextAlignment.Center;
            return new Border { Height=32, Child=entry, CornerRadius=new CornerRadius(6),
                BorderThickness=new Thickness(1), BorderBrush=B("#CBD8E9") };
        }

        internal void EditNotice(MarketRule rule,Action redraw)
        {
            var n=NoticeOptions.Read(rule.Notice);
            bool popup=rule.Popup;
            var layout=Sections(34,30,0,31,43);
            var head=new DockPanel();
            Right(head,CloseKey());
            head.Children.Add(H(Icon(BellIcon,Blue,19),Spaced(Txt("通知设置",18,Ink,true),8)));
            AtRow(layout,0,head);
            var title=Txt(StrategyTitle(rule),13,Muted);
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            AtRow(layout,1,title);
            var stack=new StackPanel();
            AtRow(layout,2,new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var feedback=Txt("",12,Red);
            feedback.TextTrimming=TextTrimming.CharacterEllipsis;
            AtRow(layout,3,feedback);

            var duration=new TextBox {Name="NoticeSeconds",Text=(n.Seconds>0?n.Seconds:prefs.Seconds).ToString()};
            var interval=new TextBox {Name="NoticeMinutes",Text=n.Minutes.ToString()};
            var seconds=H(NoticeNumber(duration),Spaced(Txt("秒",13,Muted),6,10));
            var minutes=H(NoticeNumber(interval),Spaced(Txt("分钟",13,Muted),6,10));
            var fields=H();
            var labels=new[]{"股票名称","六位代码","价格","策略名称"};
            for (int i=0;i<labels.Length;i++)
            {
                int mask=1<<i;
                var check=new CheckBox {Content=labels[i],FontSize=13,IsChecked=(n.Fields&mask)!=0,Foreground=B(Ink),
                    Margin=new Thickness(14,0,0,0),VerticalContentAlignment=VerticalAlignment.Center};
                check.Click+=delegate {if(check.IsChecked==true) n.Fields|=mask;else n.Fields&=~mask;};
                fields.Children.Add(check);
            }
            int durationMode=n.Seconds<0?2:n.Seconds==0?0:1;
            Action update=delegate {
                fields.IsEnabled=n.Speech;
                fields.Opacity=n.Speech?1:.5;
                seconds.Visibility=Visible(durationMode==1);
                minutes.Visibility=Visible(n.Frequency==3);
                feedback.Foreground=B(Muted);
                feedback.Text=!rule.Enabled?"策略扫描已关闭，请在列表中打开并保存。":
                    popup && !prefs.Popup?"桌面弹窗总开关已关。提示音和语音可独立使用。":
                    !popup && !n.Sound && !n.Speech?"此策略仅记录市场信号。":"设置按策略保存。弹窗合并时优先使用高级别策略的样式。";
            };
            var popupSwitch=Switch("此策略桌面弹窗",()=>popup,on=>{popup=on;update();},false);
            var sound=Switch("此策略提示音",()=>n.Sound,on=>{n.Sound=on;update();},false);
            var speechButton=Switch("此策略中文语音",()=>n.Speech,on=>{n.Speech=on;update();},false);
            popupSwitch.Name="NoticePopup"; sound.Name="NoticeSound"; speechButton.Name="NoticeSpeech";
            stack.Children.Add(NoticeLine("提醒方式",H(Txt("桌面弹窗",13),Spaced(popupSwitch,5,18),Txt("提示音",13),Spaced(sound,5,18),
                Txt("语音播报",13),Spaced(speechButton,5))));
            stack.Children.Add(NoticeLine("播报内容",fields));
            stack.Children.Add(NoticeLine("提醒级别",H(NoticePick("NoticeLevel",noticeLevels,n.Level,i=>n.Level=i),
                Spaced(Txt("合并同股提醒",13),25,5),Switch("同一股票合并一行",()=>n.Merge,on=>n.Merge=on,false))));
            var frequency=NoticePick("NoticeFrequency",new[]{"每次触发","本次运行仅一次","每天一次","自定义间隔"},n.Frequency,
                i=>{n.Frequency=i;update();});
            frequency.ToolTip="每只股票按此策略单独计次。间隔只过滤已触发的信号，不会缩短策略冷却时间。";
            stack.Children.Add(NoticeLine("同一股票提醒频率",H(minutes,frequency)));
            stack.Children.Add(NoticeLine("弹窗位置", H(
                NoticePick("NoticePosition",new[]{"跟随设置","右下角","左下角","右上角","左上角"},n.Position+1,i=>n.Position=i-1),
                Spaced(Txt("字号与大小",14,Ink,true),24,12),
                NoticePick("NoticeSize",new[]{"跟随设置","标准","紧凑","大字"},n.Size+1,i=>n.Size=i-1))));
            var stay=NoticePick("NoticeDuration",new[]{"跟随设置","自定义时长","手动关闭"},durationMode,i=>{durationMode=i;update();});
            stack.Children.Add(NoticeLine("停留时间",H(seconds,stay)));
            stack.Children.Add(NoticeLine("点击股票时",NoticePick("NoticeAction",noticeClicks,n.Click,i=>n.Click=i)));
            update();

            Func<bool> validate=delegate {
                update();
                feedback.Foreground=B(Red);
                int value;
                if (n.Frequency==3)
                {
                    if (!int.TryParse(interval.Text,out value) || value<1 || value>1440)
                    {feedback.Text="请输入 1 至 1440 分钟的提醒间隔。";interval.Focus();return false;}
                    n.Minutes=value;
                }
                if (durationMode==1)
                {
                    if (!int.TryParse(duration.Text,out value) || value<1 || value>300)
                    {feedback.Text="请输入 1 至 300 秒的停留时间。";duration.Focus();return false;}
                    n.Seconds=value;
                }
                else n.Seconds=durationMode==2?-1:0;
                if (n.Fields==0 && n.Speech) {feedback.Text="请至少勾选一项播报内容。";return false;}
                if (n.Fields==0) n.Fields=9;
                update();
                return true;
            };
            var listen=ActionButton("试听",delegate {
                if (!validate()) return;
                if (!n.Speech && !n.Sound) {feedback.Text="请先开启提示音或语音播报。";return;}
                if (!PlayNotices(new[]{SampleNotice(rule,n,0)},true)) feedback.Text="无法播放中文语音，请检查 Windows 语音设置。";
            },"Light");
            listen.Name="NoticeListen";
            var preview=ActionButton("预览弹窗",delegate {
                if (!validate()) return;
                if (marketToast!=null && !previewing) {feedback.Text="请先查看或关闭当前市场预警。";return;}
                PresentMarketPopup(new[]{SampleNotice(rule,n,0)},1,true);
            },"Light");
            preview.Name="NoticePreview";
            var apply=ActionButton("应用到策略",delegate {
                if (!validate()) return;
                rule.Notice=n.Encode(); rule.Popup=popup;
                if (previewing && marketToast!=null) marketToast.Close();
                CloseOverlay();
                redraw();
                Say("通知已调整，请保存扫描设置");
            },"Primary");
            apply.Name="NoticeApply";
            var footer=new DockPanel {VerticalAlignment=VerticalAlignment.Center};
            Right(footer,apply);
            footer.Children.Add(H(listen,Spaced(preview,8)));
            AtRow(layout,4,footer);
            OpenOverlay(layout,620,524);
        }
    }
}
