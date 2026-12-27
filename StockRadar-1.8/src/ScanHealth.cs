using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        StackPanel healthBody;

        internal static string HealthLabel(MarketReport r,bool stopped,bool broken)
        {
            if(broken)return "扫描连接中断";
            if(stopped || r!=null && r.Paused)return "监控已暂停";
            if(r==null || r.Received==0 && r.Failures==0)return "正在获取首轮报价";
            if(r.Received==0)return "本轮没有收到报价";
            if(!r.Live)return r.Session+"  ·  最近快照";
            if(r.Fresh*10<r.Total*8)return "报价时效不足";
            return "盘中监控";
        }

        void ShowScanHealth()
        {
            var grid=Sections(45,0,48);
            var head=new DockPanel();
            Right(head,CloseKey());
            head.Children.Add(Txt("行情状态",19,Ink,true));
            AtRow(grid,0,head);
            var body=new StackPanel();
            healthBody=body;
            body.Unloaded+=delegate {if (healthBody==body)healthBody=null;};
            AtRow(grid,1,new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var actions=new DockPanel();
            var reload=ActionButton(scanBroken?"重新连接":paused?"继续监控":"刷新行情",()=>{
                CloseOverlay(); RefreshScan();
            },"Primary");
            Right(actions,Spaced(reload,10));
            Right(actions,ActionButton("弹窗设置",()=>{CloseOverlay();OpenScanRules();},"Light"));
            actions.Children.Add(Txt("全市场数据  ·  北京时间",12,Muted));
            AtRow(grid,2,actions);
            RefreshHealth();
            OpenOverlay(grid,630,568);
        }
        void RefreshHealth()
        {
            var stack=healthBody;
            if(stack==null)return;
            var r=report;
            stack.Children.Clear();
            var live=r!=null && r.Live;
            bool stopped=paused || r!=null && r.Paused;
            bool warning=scanBroken || r!=null && !stopped && (r.Failures>0 || live && r.Received>0 && r.Fresh*10<r.Total*8);
            var head=new StackPanel();
            head.Children.Add(Txt(HealthLabel(r,paused,scanBroken),16,warning?"#975200":Blue,true));
            string hint=scanBroken?(scanError??"请重新连接扫描引擎"):
                stopped?"保留上次快照，继续监控后才会出现新信号。":
                r==null || r.Received==0 && r.Failures==0?"首轮完成后显示报价覆盖。日线正在后台恢复。":
                r.Received==0?"请检查网络，稍后刷新或切换优先行情源。":
                !live?"休市期间仅展示最近行情，新的市场预警会在交易时段判断。":
                "仅采用当前交易时段、90 秒内有成交且价格有效的报价判断信号。";
            var help=Txt(hint,13,Muted);
            help.TextWrapping=TextWrapping.Wrap;
            help.Margin=new Thickness(0,5,0,0);
            head.Children.Add(help);
            stack.Children.Add(new Border{Child=head,Padding=new Thickness(14,11,14,11),Margin=new Thickness(0,4,8,5),
                CornerRadius=new CornerRadius(8),Background=B(warning?"#FFF4DD":"#EFF5FF")});
            if(r==null)return;
            Action<string,string,string> line=(name,value,detail)=>{
                var row=new DockPanel{Height=45,Margin=new Thickness(3,0,9,0)};
                var key=Txt(name,13,Muted);key.Width=100;row.Children.Add(key);
                var extra=Txt(detail,12,Muted);
                extra.TextTrimming=TextTrimming.CharacterEllipsis;
                extra.MaxWidth=285;
                extra.ToolTip=detail;
                Right(row,Spaced(extra,10));
                var v=Txt(value,14,Ink,true);
                v.TextTrimming=TextTrimming.CharacterEllipsis;
                v.ToolTip=value;
                row.Children.Add(v);
                stack.Children.Add(new Border{Child=row,BorderBrush=B(Line),BorderThickness=new Thickness(0,0,0,1)});
            };
            Func<int,string> count=x=>x.ToString("N0")+" / "+r.Total.ToString("N0");
            Func<string,string> clock=s=>string.IsNullOrEmpty(s)?"等待首轮完成":s;
            var config=r.Config;
            var pulse=r.Pulse;
            line("最新报价",clock(r.Latest),string.IsNullOrEmpty(r.Source)?"等待行情源":r.Source);
            line("上轮报价",count(r.Received),r.Elapsed>0?"耗时 "+(r.Elapsed/1000.0).ToString("0.00")+" 秒":"等待首轮完成");
            line("上轮完成",clock(r.Last),r.Scanning?"正在扫描  "+count(r.Done):r.Failures>0?"连续异常 "+r.Failures+" 轮":config==null?"":"目标间隔 "+config.Period+" 秒");
            if(live)line("有效报价",count(r.Fresh),"用于时效检查，停牌股票不计入");
            bool disabled=config!=null && config.FlowMode=="关闭";
            line("资金可用",disabled?"已关闭":count(r.FlowReady),disabled?"资金类条件暂停判断":
                pulse==null?"等待资金数据":!string.IsNullOrWhiteSpace(pulse.FlowError)?pulse.FlowError:
                pulse.Busy?"正在采集资金数据":string.IsNullOrEmpty(pulse.FlowLast)?"等待采集":"最近采集 "+pulse.FlowLast);
            line("日线就绪",count(r.Cached),r.History??"");
            if(config==null || config.Rules==null)return;
            var f=r.Focus;
            line("重点加速",!config.Fast?"已关闭":(config.FastSeconds==3?"3":"5")+" 秒",!config.Fast?"":f==null || f.Requested==0?
                "盘中优先更新自选和接近阈值的股票":f.At+"  ·  报价 "+f.Quotes+" / "+f.Requested);
            int opted=config.Rules.Count(x=>x.Enabled && x.Popup);
            line("市场弹窗",!prefs.Popup?"总开关已关":opted==0?"未选择策略":opted+" 条策略已开启",
                "扫描已开启 "+config.Rules.Count(x=>x.Enabled)+" 条  ·  今日信号 "+r.DayEvents+" 条");
        }
    }
}
