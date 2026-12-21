using System;
using System.Linq;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        static readonly string[] shortcutNames={"Ctrl + Alt + A","Ctrl + Alt + S","Ctrl + Alt + I"};
        static readonly string[] linkActions={"询问后加入","自动加入导入自选","自动加入重点监控","仅跟随显示"};
        static string ShortName(string name){return name!=null && name.Length>10?name.Substring(0,9)+"…":name??"";}
        void GoLinks(){settingsTab=4;Navigate(3);}
        Button LinkSwitch(string key,string name,Func<bool> read,Action<bool> set)
        {
            var button=Switch(name,read,v=>{set(v);ResetLinkSession();},true);
            button.Name=key;return button;
        }
        void ShowLinkOptions()
        {
            var v=prefs.Links;
            var pick=ActionButton(boundSource==null?"选择窗口":ShortName(boundSource.ProcessName),delegate{},"Light");
            pick.Name="BindWindow";
            pick.Click+=delegate{ChooseLinkWindow(pick,w=>GoLinks());};
            pick.ToolTip=boundSource==null?"为本次运行绑定看盘窗口":boundSource.Title;
            Option("联动窗口","自动识别东方财富和益盟。其他软件需手动绑定，本次运行有效。",pick);
            Option("允许读取的软件","仅从已开启的看盘软件读取，切到模拟行情后暂停后台识别。",
                H(Txt("东方财富",13),LinkSwitch("AllowEast","东方财富",()=>v.East,x=>v.East=x),
                  Spaced(Txt("益盟",13),8),LinkSwitch("AllowYM","益盟",()=>v.YM,x=>v.YM=x),
                  Spaced(Txt("其他",13),8),LinkSwitch("AllowOther","其他软件",()=>v.Other,x=>v.Other=x)));
            Option("自动识别选中股票","仅当前台看盘窗口切换股票后执行下方操作。",
                LinkSwitch("AutoDetect","自动识别选中股票",()=>v.Auto,x=>v.Auto=x));
            Option("跟随看盘","显示独立的置顶小窗。点击锁定后，暂停跟随切换。",
                LinkSwitch("LinkFollow","跟随看盘",()=>v.Follow,x=>v.Follow=x));
            Option("识别后操作","适用于自动识别、复制单只股票或快捷键。批量与框选始终先核对。",
                Choices(linkActions,()=>v.Action,i=>{v.Action=i;ResetLinkSession();}));
            Option("识别方式","自动模式优先读选中行，失败后尝试已框选的单只代码区域。",
                Choices(new[]{"自动选择","窗口识别","框选区域"},()=>v.Method,i=>{v.Method=i;ResetLinkSession();}));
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
            Note("如看盘软件未公开选中行，先通过「一键导入 → 框选代码」框住当前股票的六位代码。跟随模式只使用本次运行已绑定的窗口和区域，不保存截图。");
        }
        bool Permitted(LinkWindow w)
        {
            var v=prefs.Links;
            return w!=null && (w.Kind=="east"?v.East:w.Kind=="ym"?v.YM:v.Other);
        }
        void ChooseLinkWindow(Button owner,Action<LinkWindow> ready)
        {
            if(prefs.Custom){Say("测试模式未读取桌面窗口");return;}
            var windows=LinkReader.Windows().Where(Permitted).ToList();
            var names=new[]{"取消绑定，自动识别"}.Concat(windows.Select(w=>ShortName(w.ProcessName)+"   ·   "+
                (w.Title.Length>38?w.Title.Substring(0,38)+"…":w.Title))).ToArray();
            Menu(owner,names,0,i=>{
                boundSource=i==0?null:windows[i-1];
                areaSource=null; selectedArea=null;
                ResetLinkSession();
                ready(boundSource);
            },windows.Count==0?"未找到可见的允许窗口":"选择看盘窗口 · 仅本次运行");
        }
        LinkWindow ManualTarget()
        {
            if(prefs.Custom)return null;
            if(boundSource!=null)return Permitted(boundSource)&&LinkReader.IsValid(boundSource)?boundSource:null;
            return LinkReader.Foreground(prefs.Links.East,prefs.Links.YM);
        }
    }
}
