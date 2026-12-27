using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        static readonly string[] shortcutNames={"Ctrl + Alt + A","Ctrl + Alt + S","Ctrl + Alt + I"};
        static readonly string[] linkActions={"询问后加入","自动加入导入自选","自动加入重点监控","仅跟随显示"};
        static readonly string[] linkMethods={"自动选择","选中行与标题","仅框选区域","仅窗口标题"};
        TextBlock linkStatusName,linkStatusNote;
        Button linkSourceButton;
        string linkLastStatus="";
        bool linkWarning;
        internal void OpenLinkSettings()
        {
            if(closed)return;
            if(!Window.IsActive && !prefs.Custom)RestoreDesktop();
            if(Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible){Say("请先完成当前操作");return;}
            settingsTab=4;Navigate(3);
        }
        Button LinkSwitch(string key,string name,Func<bool> read,Action<bool> set)
        {
            var button=Switch(name,read,v=>{set(v);ResetLinkSession();},true);
            button.Name=key;return button;
        }
        void ShowLinkOptions()
        {
            var v=prefs.Links;
            Label("PageTitle").Text="看盘联动";
            Label("PageDesc").Text="在本机识别股票代码";
            var card=new DockPanel();
            var test=ActionButton("测试识别",delegate{},"Primary");
            test.Name="TestLink";test.ToolTip="仅测试识别，不自动加入股票，不调用 AI。";
            test.Click+=delegate{TestLink(test);};
            Right(card,test);
            linkSourceButton=ActionButton("选择窗口",delegate{},"Light");
            linkSourceButton.Name="BindWindow";
            linkSourceButton.Click+=delegate{ChooseLinkWindow(linkSourceButton,w=>RefreshLinkStatus());};
            Right(card,Spaced(linkSourceButton,8,9));
            var symbol=Icon("M9.5,14.5 L14.5,9.5 M9,6 L12,3 A6,6 0 0 1 21,12 L18,15 M15,18 L12,21 A6,6 0 0 1 3,12 L6,9",Blue,22);
            symbol.Margin=new Thickness(0,0,13,0);
            card.Children.Add(symbol);
            var status=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            linkStatusName=Txt("",15,Ink,true);linkStatusName.Name="LinkStatusName";
            linkStatusName.TextTrimming=TextTrimming.CharacterEllipsis;
            linkStatusNote=Txt("",13,Muted);linkStatusNote.Name="LinkStatusNote";
            linkStatusNote.TextWrapping=TextWrapping.Wrap;linkStatusNote.Margin=new Thickness(0,5,0,0);
            status.Children.Add(linkStatusName);status.Children.Add(linkStatusNote);
            card.Children.Add(status);
            Stack("Body").Children.Add(new Border{Background=B("#EDF4FF"),CornerRadius=new CornerRadius(9),
                Margin=new Thickness(22,14,22,0),Padding=new Thickness(17,13,14,13),MinHeight=78,Child=card});
            RefreshLinkStatus();
            Option("允许读取的软件","仅识别已开启的来源，测试不会改动自选。",
                H(Txt("东方财富",13),LinkSwitch("AllowEast","东方财富",()=>v.East,x=>v.East=x),
                  Spaced(Txt("同花顺",13),10),LinkSwitch("AllowTHS","同花顺",()=>v.THS,x=>v.THS=x),
                  Spaced(Txt("通达信",13),10),LinkSwitch("AllowTDX","通达信",()=>v.TDX,x=>v.TDX=x),
                  Spaced(Txt("益盟",13),10),LinkSwitch("AllowYM","益盟",()=>v.YM,x=>v.YM=x)));
            Option("其他看盘软件","须手动选择窗口，绑定只在本次运行有效。请勿选择交易或账户页面。",
                LinkSwitch("AllowOther","其他软件",()=>v.Other,x=>v.Other=x));
            Option("跟随看盘","打开置顶小窗。只开跟随时不会自动添加股票，锁定后保留当前股票。",
                LinkSwitch("LinkFollow","跟随看盘",()=>v.Follow,x=>v.Follow=x));
            var method=Choices(linkMethods,()=>v.Method,i=>{v.Method=i;ResetLinkSession();});
            method.Name="LinkMethod";
            Option("识别方式","先尝试选中行和标题，无法识别时再用框选。若标题有代码，可选「仅窗口标题」。",method);
            Option("自动识别选中股票","前台看盘窗口连续两次识别一致后，执行下方操作。",
                LinkSwitch("AutoDetect","自动识别选中股票",()=>v.Auto,x=>v.Auto=x));
            Option("识别后操作","适用于自动识别、复制单只股票和快捷键。框选、信息冲突时只供核对。",
                Choices(linkActions,()=>v.Action,i=>{v.Action=i;ResetLinkSession();}));
            Option("快捷键导入","在看盘窗口按快捷键。快捷键占用时请改选其他组合。",
                H(Spaced(Choices(shortcutNames,()=>v.Key,i=>{v.Key=i;ResetLinkSession();}),0,9),
                    LinkSwitch("LinkHotkey","快捷键",()=>v.Shortcut,x=>v.Shortcut=x)));
            Option("复制后识别","只处理允许的前台看盘软件新复制的文本，不读取其他程序的剪贴板。",
                LinkSwitch("WatchCopy","复制后识别",()=>v.ClipboardWatch,x=>v.ClipboardWatch=x));
            Option("手动导入","关闭后隐藏对应的导入入口。仍可手工输入代码。",
                H(Txt("选文件",13),LinkSwitch("UseFiles","选文件",()=>v.Files,x=>v.Files=x),
                  Spaced(Txt("粘贴",13),10),LinkSwitch("UsePaste","粘贴",()=>v.Paste,x=>v.Paste=x)));
            Option("看盘窗口识别","框选仅识别六位代码，窗口尺寸变化后需重新框选。",
                H(Txt("选中股票",13),LinkSwitch("UseSelected","选中股票",()=>v.Selection,x=>v.Selection=x),
                  Spaced(Txt("读取列表",13),6),LinkSwitch("UseBatch","读取列表",()=>v.Batch,x=>v.Batch=x),
                  Spaced(Txt("框选",13),6),LinkSwitch("UseRegion","框选",()=>v.Region,x=>v.Region=x)));
            Option("导入自选","已保存 "+prefs.Library.Count.ToString("N0")+" 只。按全市场扫描间隔更新，重点列表上限 50 只。",
                ActionButton("管理名单",OpenLibrary,"Light"));
            Note("找不到窗口时，先还原看盘窗口，检查来源开关和两个程序的运行权限。未公开股票代码时，可用「一键导入 → 框选代码」选取单行六位代码，调整窗口尺寸后需重新框选。\n\n仅使用窗口公开信息或主动框选的区域。识别在本机完成，不保存截图。切到模拟行情后暂停后台识别。");
        }
        void LinkStatus(string message,bool warning=false)
        {
            linkLastStatus=string.IsNullOrEmpty(message)?"":DateTime.Now.ToString("HH:mm:ss")+"  "+message;
            linkWarning=warning;
            RefreshLinkStatus();
        }
        void RefreshLinkStatus()
        {
            if(closed || page!=3 || settingsTab!=4 || linkStatusName==null)return;
            var opt=prefs.Links;
            string state=!Real?"模拟行情，后台暂停":paused?"监控已暂停":linkedLocked?"已锁定":
                opt.Auto || opt.Follow?"等待前台看盘窗口":opt.ClipboardWatch || opt.Shortcut?"已开启快捷识别":"仅手动识别";
            string source=boundSource==null?"自动匹配前台软件":"已绑定 "+LinkReader.SourceName(boundSource);
            linkStatusName.Text=source+"    ·    "+state;
            linkStatusName.ToolTip=linkStatusName.Text;
            linkSourceButton.Content=boundSource==null?"选择窗口":"更换窗口";
            linkSourceButton.ToolTip=boundSource==null?"指定本次运行的看盘窗口":"更换或解除绑定";
            string tip=boundSource==null?"先在看盘软件里选中一只股票，再点「测试识别」。":"只跟随当前绑定窗口。可在「更换窗口」中恢复自动匹配。";
            if(!opt.Selection && opt.Method!=2)tip="「选中股票」已关闭，请在下方开启或改用框选区域。";
            if(opt.Method==2 && string.IsNullOrEmpty(selectedArea))tip="请先到「一键导入 → 框选代码」设置单只代码区域。";
            linkStatusNote.Text=linkLastStatus.Length>0?linkLastStatus:tip;
            linkStatusNote.ToolTip=linkStatusNote.Text;
            linkStatusNote.Foreground=B(linkWarning?"#985211":Muted);
        }
        internal void TestLink(Button owner)
        {
            if(prefs.Custom){LinkStatus("测试配置不会读取桌面窗口。");return;}
            var source=boundSource??ManualTarget();
            if(source!=null){ProbeLink(owner,source);return;}
            ChooseLinkWindow(owner,w=>{if(w!=null)ProbeLink(owner,w);},true);
        }
        async void ProbeLink(Button owner,LinkWindow source)
        {
            int revision=linkRevision;
            owner.IsEnabled=false;
            LinkStatus("正在测试 "+LinkReader.SourceName(source)+"，不会加入自选…");
            try{
                var result=await ReadLinkedSource(source,true);
                if(closed || revision!=linkRevision)return;
                if(result.Text.Length==0 || !Permitted(source) || !LinkReader.IsValid(source)){
                    LinkStatus(result.Text.Length==0?result.Message:"来源已变化，请重新选择窗口。",true);return;
                }
                if(!importRoster.ContainsKey(result.Text)){LinkStatus("未在沪深北 A 股名单中找到此代码。",true);return;}
                LinkStatus(LinkReader.SourceName(source)+" · "+result.Channel+"   "+ImportName(result.Text)+"  "+
                    result.Text.ToUpperInvariant()+(result.Review?"   "+result.Message:"   识别成功"),result.Review);
            }catch(Exception){if(!closed && revision==linkRevision)LinkStatus("未能识别，请检查窗口权限或尝试框选。",true);}
            finally{owner.IsEnabled=true;}
        }
        bool Permitted(LinkWindow w)
        {
            return LinkReader.Permitted(w,prefs.Links);
        }
        void ChooseLinkWindow(Button owner,Action<LinkWindow> ready,bool test=false)
        {
            if(prefs.Custom){Say("测试模式未读取桌面窗口");return;}
            var windows=LinkReader.Windows().Where(Permitted).OrderBy(w=>w.Kind=="other").ToList();
            if(windows.Count==0){
                const string help="请还原看盘窗口并开启对应来源，检查两个程序的运行权限。";
                if(test || boundSource==null){LinkStatus(help,true);Say(help);return;}
            }
            var names=windows.Select(w=>LinkReader.SourceName(w)+"   ·   "+
                (w.Title.Length>35?w.Title.Substring(0,35)+"…":w.Title)).ToList();
            if(!test)names.Insert(0,"取消绑定，自动匹配");
            int selected=test?-1:boundSource==null?0:windows.FindIndex(w=>LinkReader.Same(w,boundSource))+1;
            Menu(owner,names.ToArray(),!test && boundSource!=null && selected==0?-1:selected,i=>{
                var next=test?windows[i]:i==0?null:windows[i-1];
                if(next!=null && (!Permitted(next) || !LinkReader.IsValid(next))){Say("窗口已变化，请重新选择");return;}
                if(test){ready(next);return;}
                boundSource=next;
                areaSource=null; selectedArea=null;
                ResetLinkSession();
                ready(boundSource);
            },test?"选择测试窗口 · 不会绑定":"选择看盘窗口 · 仅本次运行");
        }
        LinkWindow ManualTarget()
        {
            if(prefs.Custom)return null;
            if(boundSource!=null)return Permitted(boundSource)&&LinkReader.IsValid(boundSource)?boundSource:null;
            return LinkReader.Foreground(prefs.Links,true);
        }
    }
}
