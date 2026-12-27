using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        internal Window linkWindow;
        internal bool linkedLocked;
        internal string linkedCode;
        TextBlock linkedName,linkedPrice,linkedSource,linkedTime,linkedSignal;
        Button linkedImport,linkedWatch,linkedPin;
        bool quotePending;
        double linkX=double.NaN,linkY=double.NaN;
        void PlaceLink(Window w)
        {
            var area=SystemParameters.WorkArea;
            w.Left=double.IsNaN(linkX)?area.Right-w.Width-16:Math.Max(area.Left,Math.Min(area.Right-w.Width,linkX));
            w.Top=double.IsNaN(linkY)?area.Top+18:Math.Max(area.Top,Math.Min(area.Bottom-w.Height,linkY));
            w.Closed+=delegate {
                linkX=w.Left;linkY=w.Top;
                if(w==linkWindow){linkWindow=null;linkedCode=null;linkedLocked=false;EndAiFollow();RefreshLinkStatus();}
                PositionMarketPopup();
            };
            w.Show();
            PositionMarketPopup();
        }
        void OfferList(ImportResult data)
        {
            if(linkWindow!=null)linkWindow.Close();
            var box=new StackPanel();
            var w=linkWindow=Tool("StockRadar · 已复制名单",375,117,box);
            linkedLocked=true;
            var header=new DockPanel();
            Right(header,CloseButton(w));
            header.Children.Add(Txt("从看盘软件复制了 "+data.Symbols.Count.ToString("N0")+" 只股票",15,Ink,true));
            box.Children.Add(header);
            var open=ActionButton("核对后导入",()=>{
                if(Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible){RestoreDesktop();Say("请先完成当前操作");return;}
                w.Close();RestoreDesktop();PreviewImport(data,"剪贴板");
            },"Primary");
            open.Margin=new Thickness(0,9,0,0);
            box.Children.Add(open);
            PlaceLink(w);
        }
        void CreateFollow()
        {
            var box=new StackPanel();
            var w=linkWindow=Tool("StockRadar · 跟随看盘",438,229,box);
            var header=new DockPanel{Height=31};
            Right(header,CloseButton(w));
            linkedPin=ActionButton("锁定",()=>{
                linkedLocked=!linkedLocked;
                linkedPin.Content=linkedLocked?"解除锁定":"锁定";
                linkedPin.Foreground=B(linkedLocked?"#A55C0A":Blue);
                LinkLockChanged();
            });
            linkedPin.Name="FollowPin";linkedPin.Foreground=B(Blue);
            Right(header,Spaced(linkedPin,0,5));
            var settings=ActionButton("联动设置",OpenLinkSettings);
            settings.Name="FollowSettings";settings.FontSize=12;
            settings.ToolTip="选择看盘软件、调整识别方式并测试";
            Right(header,settings);
            linkedSource=Txt("",12,Muted);linkedSource.TextTrimming=TextTrimming.CharacterEllipsis;
            linkedSource.Cursor=Cursors.SizeAll;
            linkedSource.MouseLeftButtonDown+=(o,e)=>{if(e.LeftButton==MouseButtonState.Pressed){w.DragMove();PositionMarketPopup();}};
            header.Children.Add(linkedSource);box.Children.Add(header);
            linkedName=Txt("",18,Ink,true);
            linkedName.TextTrimming=TextTrimming.CharacterEllipsis;
            linkedName.Margin=new Thickness(0,7,0,0);
            box.Children.Add(linkedName);
            linkedPrice=Txt("",18,Ink,true);
            linkedPrice.Margin=new Thickness(0,4,0,0);
            box.Children.Add(linkedPrice);
            linkedTime=Txt("",12,Muted);linkedTime.Margin=new Thickness(0,5,0,0);
            linkedTime.TextTrimming=TextTrimming.CharacterEllipsis;
            box.Children.Add(linkedTime);
            linkedSignal=Txt("",13,Blue);
            linkedSignal.TextTrimming=TextTrimming.CharacterEllipsis;
            box.Children.Add(new Border{Background=B("#F0F5FF"),CornerRadius=new CornerRadius(6),
                Child=linkedSignal,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,9,0,9)});
            linkedImport=ActionButton("加自选",()=>SaveLinked(false),"Light");
            linkedImport.ToolTip="加入导入自选，不占用重点股名额";
            linkedImport.Name="FollowImport";
            linkedWatch=ActionButton("加重点",()=>SaveLinked(true),"Light");
            linkedWatch.Name="FollowWatch";
            var chartButton=ActionButton("查看 K 线",()=>{
                if(linkedCode==null || !Real)return;
                RestoreDesktop();
                if(Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible){Say("请先完成当前操作");return;}
                ShowCandles(new MarketRow{Code=linkedCode,Name=ImportName(linkedCode)});
            },"Light");
            var ai=ActionButton("AI 解读",()=>OpenAiLinked(linkedCode),"Primary");
            ai.Name="FollowAi";ai.ToolTip="在看盘助手中跟随这只股票，点击发送才调用 API";
            var official=OfficialButton(()=>linkedCode,"FollowOfficial");
            var actions=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=5,Margin=new Thickness(-3,0,-3,0)};
            foreach(var b in new[]{ai,chartButton,official,linkedImport,linkedWatch}){
                b.Margin=new Thickness(3,0,3,0); b.Padding=new Thickness(0); b.FontSize=13;
                actions.Children.Add(b);
            }
            box.Children.Add(actions);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
            timer.Tick+=delegate{RefreshLinked();};
            w.Closed+=delegate{timer.Stop();};
            PlaceLink(w);timer.Start();
        }
        void MarkLinked()
        {
            if(linkedCode==null)return;
            bool saved=prefs.Library.Contains(linkedCode);
            linkedImport.IsEnabled=!saved;
            linkedImport.Content=saved?"已导入":"加自选";
            bool watching=Stocks.Any(s=>s.Symbol==linkedCode && s.Watched);
            linkedWatch.IsEnabled=!watching;
            linkedWatch.Content=watching?"已重点监控":"加重点";
        }
        internal string StoreLinked(string code,bool focus)
        {
            if(!Real || !importRoster.ContainsKey(code))return "识别失败";
            if(!focus)return prefs.Library.Contains(code)?"已在导入自选":AddImported(code)?"已加入导入自选":"保存失败";
            if(Stocks.Any(x=>x.Symbol==code && x.Watched))return "已在重点监控";
            if(Stocks.Count>=Preferences.Capacity && !Stocks.Any(x=>x.Symbol==code))return "重点已满，可改为加入导入自选";
            Track(new MarketRow{Code=code,Name=ImportName(code)},false);
            if(page==0)RenderQuotes();
            return Stocks.Any(x=>x.Symbol==code && x.Watched)?"已加入重点监控":"加入重点失败";
        }
        void SaveLinked(bool focus)
        {
            if(linkedCode==null || !Real)return;
            linkedSource.Text=StoreLinked(linkedCode,focus);
            MarkLinked();
        }
        internal void PresentLinked(string code,int action,string source)
        {
            if(!Real || closed || !importRoster.ContainsKey(code))return;
            if(linkWindow!=null && linkedCode==null)linkWindow.Close();
            if(linkWindow==null)CreateFollow();
            linkedCode=code;
            FollowAiLinked(code);
            linkedSource.Text="跟随看盘   ·   "+source;
            linkedName.Text=ImportName(code)+"   "+code.ToUpperInvariant();
            linkedPrice.Text="等待报价";linkedPrice.Foreground=B(Muted);
            linkedSignal.Text="正在查询最近的市场信号…"; linkedSignal.ToolTip=null;
            linkedTime.Text="读取全市场扫描快照";
            MarkLinked();
            if(action==1 || action==2)SaveLinked(action==2);
            if(scanner==null){linkedTime.Text="扫描暂不可用";linkedSignal.Text="未找到可用的市场信号";return;}
            RefreshLinked();
        }
        internal async void RefreshLinked()
        {
            if(quotePending || linkWindow==null || linkedCode==null || scanner==null)return;
            var host=scanner;
            var id=linkedCode;
            quotePending=true;
            try{
                var data=await host.Request("inspect","code="+id);
                if(host!=scanner || id!=linkedCode || closed || linkWindow==null)return;
                var row=data.Rows==null?null:data.Rows.FirstOrDefault();
                if(row==null){
                    linkedTime.Text="暂未获得报价";linkedSignal.Text=data.Error??"暂无市场信号";return;
                }
                linkedPrice.Text=row.Price>0?Number(row.Price)+"    "+Pct(row.Change)+(row.MA>0?"     MA20  "+Number(row.MA):""):"暂无报价";
                linkedPrice.Foreground=B(row.Price>0?Sign(row.Change):Muted);
                linkedTime.Text=(paused?"监控已暂停":row.Status)+"   "+row.Via+"   "+DatePart(row.At);
                linkedTime.ToolTip=linkedTime.Text;
                var hit=data.Events==null?null:data.Events.FirstOrDefault();
                linkedSignal.Text=hit==null?"未找到这只股票的市场预警":"最近  "+DatePart(hit.Time)+"   "+hit.Rule;
                linkedSignal.ToolTip=hit==null?null:hit.Time+"   "+hit.Rule+"\n"+hit.Detail;
                MarkLinked();
            }finally{
                quotePending=false;
                if(linkedCode!=null && linkedCode!=id)RefreshLinked();
            }
        }
    }
}
