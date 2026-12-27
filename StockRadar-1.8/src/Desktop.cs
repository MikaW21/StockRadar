using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace StockRadar
{
    public sealed class DesktopOptions
    {
        public bool Advanced,Tray;
        public bool Night=true, Dense;
        public int ListPercent=44;
        public bool Trend=true,Speed=true,Ratio=true;
        public int Scale=100, Font, Scheme, MiniScale=100, Opacity=100, Refresh=3, Position, Size;
        public Dictionary<string,string> Groups=new Dictionary<string,string>();

        public string Encode() { return new JavaScriptSerializer().Serialize(this); }
        internal static DesktopOptions Decode(string json)
        {
            if (string.IsNullOrWhiteSpace(json))return new DesktopOptions();
            var v=new JavaScriptSerializer{RecursionLimit=8}.Deserialize<DesktopOptions>(json);
            if (v==null || v.Groups==null || v.Groups.Count>500 ||
                v.Groups.Any(g=>g.Key.Length>20 || string.IsNullOrEmpty(g.Value) || g.Value.Length>8) ||
                !new[]{100,110,120,130}.Contains(v.Scale) || !new[]{80,100,125}.Contains(v.MiniScale) ||
                !new[]{60,75,90,100}.Contains(v.Opacity) || !new[]{3,5,10,15}.Contains(v.Refresh) ||
                v.ListPercent<28 || v.ListPercent>65 || v.Font<0 || v.Font>2 || v.Scheme<0 || v.Scheme>2 || v.Position<0 || v.Position>3 || v.Size<0 || v.Size>2)
                throw new FormatException("显示设置无效");
            return v;
        }
    }

    internal partial class Radar
    {
        double appliedScale=1;
        int settingsTab;
        Forms.NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        bool quitRequested;
        const string StartupKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        string StartupName {get{return "StockRadar";}}
        string StartupCommand { get {return "\""+System.Reflection.Assembly.GetExecutingAssembly().Location+"\" --background";} }

        void SetupDesktop()
        {
            // 高 DPI 或远程桌面可能只有不到 988×580 个逻辑像素。
            var area = SystemParameters.WorkArea;
            if (area.Width > 1 && area.Height > 1)
            {
                Window.MinWidth = Math.Min(Window.MinWidth,area.Width);
                Window.MinHeight = Math.Min(Window.MinHeight,area.Height);
            }
            WindowChrome.SetIsHitTestVisibleInChrome(Btn("WorkspaceMode"),true);
            WindowChrome.SetIsHitTestVisibleInChrome(Btn("AiButton"),true);
            System.Windows.Automation.AutomationProperties.SetName(Btn("AiButton"),"AI 看盘");
            System.Windows.Automation.AutomationProperties.SetName(Btn("Import"),"一键导入");
            Bind("WorkspaceMode",ToggleWorkspace);
            ApplyDisplay();
            if (prefs.Custom) return;
            Window.Loaded+=delegate {
                if (Environment.GetCommandLineArgs().Contains("--background") && EnsureTray()) HideDesktop();
            };
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if(!quitRequested && prefs.View.Tray && EnsureTray())
                {
                    e.Cancel=true;
                    HideDesktop();
                }
            };
            System.Windows.Application.Current.SessionEnding+=delegate { quitRequested=true; };
        }
        internal void ToggleWorkspace()
        {
            prefs.View.Advanced=!prefs.View.Advanced;
            settingsTab=0;
            ApplyDisplay();
            Save();
            Navigate(page);
        }
        void ApplyScale()
        {
            var w=Window.ActualWidth>1 ? Window.ActualWidth:Window.Width;
            var h=Window.ActualHeight>1 ? Window.ActualHeight:Window.Height;
            if (w<=1 || h<=1)return;
            var target=Math.Max(0.5,Math.Min(prefs.View.Scale/100.0,Math.Min(w/988,h/580)));
            if (Math.Abs(appliedScale-target)>.001)
            {
                appliedScale=target;
                Find<Border>("Frame").LayoutTransform=new ScaleTransform(target,target);
                WindowChrome.GetWindowChrome(Window).CaptionHeight=50*target;
            }
            SizeDesk();
        }
        void ApplyDisplay()
        {
            var v=prefs.View;
            Btn("AddStock").Visibility=Visible(Real && v.Advanced);
            Btn("WorkspaceMode").Content=WithIcon("M4,6 H20 M4,12 H20 M4,18 H20 M9,3 V9 M15,9 V15 M10,15 V21",
                v.Advanced?"高级模式":"简洁模式","#A2C5F6",false,15);
            Btn("WorkspaceMode").ToolTip=v.Advanced?"切换到简洁模式，保留所有策略":"切换到高级模式，编辑行情源、组合策略和通知";
            System.Windows.Automation.AutomationProperties.SetName(Btn("WorkspaceMode"),v.Advanced?"高级模式":"简洁模式");
            rising=new[]{Red,Green,"#C35908"}[v.Scheme];
            falling=new[]{Green,Red,"#275FC9"}[v.Scheme];
            Plot.Up=((SolidColorBrush)B(rising)).Color;
            Plot.Down=((SolidColorBrush)B(falling)).Color;
            CandlePlot.Up=B(rising); CandlePlot.Down=B(falling);
            tones[0]=rising; tones[1]=falling;
            SetDeskPalette();
            chart.InvalidateVisual();
            foreach(var row in quotes.Values) { FormatRow(row); row.Line.InvalidateVisual(); }
            ApplyMiniStyle();
            ApplyScale(); PaintNavigation();
        }
        void FormatRow(Row row)
        {
            double z=prefs.View.Font;
            row.Name.FontSize=(prefs.View.Dense ? 13.5 : 14.5)+z*1.5;
            row.Code.FontSize=(prefs.View.Dense ? 10.5 : 11.5)+z;
            row.Border.Height=(prefs.View.Dense ? 36 : 49)+z*5;
            row.Line.Height=prefs.View.Dense?22:28;
            foreach(var t in new[]{row.Price,row.Speed,row.Ratio,row.Change})
            {
                t.FontSize=(prefs.View.Dense?14:15.5)+1.5*z;
                t.TextTrimming=TextTrimming.CharacterEllipsis;
                t.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=t});
            }
        }
        void ApplyMiniStyle()
        {
            if(mini==null)return;
            var scale=prefs.View.MiniScale/100.0;
            mini.Width=360*scale;mini.Height=255*scale;
            mini.Opacity=prefs.View.Opacity/100.0;
            ((Border)mini.Content).LayoutTransform=new ScaleTransform(scale,scale);
            if(!double.IsNaN(mini.Left))mini.Left=Math.Min(mini.Left,SystemParameters.WorkArea.Right-mini.Width);
            if(!double.IsNaN(mini.Top))mini.Top=Math.Min(mini.Top,SystemParameters.WorkArea.Bottom-mini.Height);
            UpdateMini();
            PositionMarketPopup();
        }
        bool EnsureTray()
        {
            if(prefs.Custom)return false;
            if(tray!=null)return true;
            try
            {
                trayIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("打开 StockRadar",null,delegate {RestoreDesktop();});
                var pause=menu.Items.Add("暂停监控",null,delegate {Toggle();});
                menu.Opening+=delegate {pause.Text=paused?"继续监控":"暂停监控";};
                menu.Items.Add("退出",null,delegate {quitRequested=true;Window.Close();});
                tray=new Forms.NotifyIcon{Icon=trayIcon,Text="StockRadar 股市雷达",ContextMenuStrip=menu,Visible=true};
                tray.DoubleClick+=delegate {RestoreDesktop();};
                tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)RestoreDesktop();};
                return true;
            }
            catch(Exception) { DisposeTray();Say("系统托盘不可用，保留主窗口");return false; }
        }
        void HideDesktop()
        {
            Window.ShowInTaskbar=false;
            Window.Hide();
        }
        internal void RestoreDesktop()
        {
            if (closed)return;
            Window.ShowInTaskbar=true;
            Window.Show();
            if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
            Window.Activate();
        }
        void DisposeTray()
        {
            if(tray!=null)
            {
                tray.Visible=false;
                if(tray.ContextMenuStrip!=null)tray.ContextMenuStrip.Dispose();
                tray.Dispose();tray=null;
            }
            if(trayIcon!=null){trayIcon.Dispose();trayIcon=null;}
        }
        bool Startup()
        {
            if(prefs.Custom)return false;
            try {return string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+StartupKey,StartupName,null) as string,
                StartupCommand,StringComparison.OrdinalIgnoreCase);}
            catch(Exception){return false;}
        }
        void SetStartup(bool enabled)
        {
            if(prefs.Custom)return;
            try
            {
                using(var key=Registry.CurrentUser.CreateSubKey(StartupKey))
                {
                    if(enabled)key.SetValue(StartupName,StartupCommand);
                    else if(Startup())key.DeleteValue(StartupName,false);
                }
                Say(enabled?"将在本机登录时启动到托盘":"已关闭登录时启动");
            }
            catch(Exception){Say("无法修改本机启动设置");}
        }
        Button ChoiceValues(int[] values,string suffix,Func<int> read,Action<int> apply)
        {
            return Choices(values.Select(v=>v+suffix).ToArray(),()=>Math.Max(0,Array.IndexOf(values,read())),
                i=>{ apply(values[i]); ApplyDisplay(); });
        }
        bool ShowDesktopOptions()
        {
            var v=prefs.View;
            var bar=Stack("PageActions");
            string[] captions={"常用","提醒","显示","备份","智能联动"};
            for (int i=0;i<captions.Length;i++)
            {
                int k=i;
                var tab=Chip(captions[i],settingsTab==i,()=>{settingsTab=k;Navigate(3);});
                tab.Name="SettingsTab"+k;
                bar.Children.Add(Spaced(tab,6));
            }
            if(settingsTab==4){ShowLinkOptions();return true;}
            if(settingsTab==1)
            {
                Option("弹窗位置","全市场策略可以在「通知」中单独指定位置。",
                    Choices(new[]{"右下角","左下角","右上角","左上角"},()=>v.Position,i=>v.Position=i));
                Option("弹窗大小","重点预警和默认市场弹窗的字号及尺寸。",
                    Choices(new[]{"标准","紧凑","大字"},()=>v.Size,i=>v.Size=i));
                return false;
            }
            if(settingsTab==0)
            {
                Option("界面模式","简洁模式保留日常操作，高级模式可编辑组合策略、通知与行情源。",
                    ActionButton(v.Advanced?"切换到简洁模式":"切换到高级模式",ToggleWorkspace,"Light"));
                var aiSettings=ActionButton("配置 AI",OpenAiSettings,"Light");
                aiSettings.Name="OpenAiSettings";
                Option("AI 看盘","配置 API 密钥和模型，在个股详情中使用 AI 解读。",aiSettings);
                if(Real)Option(v.Advanced?"行情源、组合策略与弹窗":"全市场弹窗",
                    "扫描设置需点击保存，切换界面模式不会停用已有策略。",ActionButton("打开设置",OpenScanRules,"Light"));
                Option("桌面弹窗总开关","控制重点与全市场弹窗。提示音和语音由各自开关控制。",
                    Switch("桌面弹窗总开关",()=>prefs.Popup,SetDesktopPopup));
                Option("关闭时留在托盘","点击窗口右上角的关闭键后继续监控。右键托盘图标可以退出。",
                    Switch("关闭时留在托盘",()=>v.Tray,on=>{ v.Tray=on && (prefs.Custom||EnsureTray());if(!on)DisposeTray(); }));
                Option("开机自动启动","登录 Windows 后自动启动到托盘。移动 EXE 后需重新开启。",Switch("开机自动启动",Startup,SetStartup));
                Option("自选股字号","放大行情列表的名称、价格和涨跌幅。",Choices(new[]{"标准","较大","大字"},()=>v.Font,i=>{v.Font=i;ApplyDisplay();}));
                if(v.Advanced) Option("重点列表刷新","腾讯行情盘中请求目标间隔，实际频率取决于连接状态。",
                    ChoiceValues(new[]{3,5,10,15}," 秒",()=>v.Refresh,n=>v.Refresh=n));
                Note("可在「提醒」调整声音与弹窗，在「显示」管理列表、缩放和悬浮窗。");
                return true;
            }
            if(settingsTab==2)
            {
                Option("界面缩放","窗口较小时自动缩小以适应屏幕。",ChoiceValues(new[]{100,110,120,130},"%",()=>v.Scale,n=>v.Scale=n));
                Option("涨跌颜色","应用于报价、分时走势与 K 线。",Choices(new[]{"红涨绿跌","绿涨红跌","橙涨蓝跌"},()=>v.Scheme,i=>{v.Scheme=i;ApplyDisplay();}));
                Option("自选分组","为选中股票指定分组，也可以右键股票行。",ActionButton("设置分组",()=>EditGroup(current),"Light"));
                Option("深色盘面","应用到行情监控、市场扫描和热门榜单。可在监控页用日月图标切换。",
                    Switch("深色盘面",()=>v.Night,on=>{v.Night=on; ApplyDisplay();}));
                Option("紧凑行距","缩小行情和扫描列表的行距，适合同时观察较多股票。",
                    Switch("紧凑行距",()=>v.Dense,on=>{v.Dense=on; ApplyDisplay();}));
                Option("行情列表显示列","列表空间较窄时自动隐藏涨速和量比，向右拖动分隔线可恢复。",
                    H(Txt("走势",13),Switch("走势",()=>v.Trend,on=>{v.Trend=on;HeaderLayout();}),
                    Spaced(Txt("短时涨速",13),12),Switch("短时涨速",()=>v.Speed,on=>{v.Speed=on;HeaderLayout();}),
                    Spaced(Txt("量比",13),12),Switch("量比",()=>v.Ratio,on=>{v.Ratio=on;HeaderLayout();})));
                Option("悬浮窗大小","调整置顶分时小窗。",ChoiceValues(new[]{80,100,125},"%",()=>v.MiniScale,n=>v.MiniScale=n));
                Option("悬浮窗不透明度","数值越小越透明。",ChoiceValues(new[]{60,75,90,100},"%",()=>v.Opacity,n=>v.Opacity=n));
                return true;
            }
            Option("个人设置","包含界面、分组、自选股、重点预警及通知偏好。请妥善保存导出文件。",
                H(Spaced(ActionButton("导入",()=>SettingsFile(false),"Light"),0,10),ActionButton("导出",()=>SettingsFile(true),"Light")));
            if(Real)Option("全市场策略","切换到高级模式后，在「管理策略」中单独导入和导出。",ActionButton("管理策略",()=>{
                v.Advanced=true;Save();ApplyDisplay();OpenScanRules();
            },"Light"));
            Option("恢复默认偏好","保留自选股、分组、扫描策略和本机启动项。",ActionButton("恢复默认",()=>{
                if(MessageBox.Show(Window,"恢复显示、刷新、托盘和重点通知偏好？","恢复默认",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                prefs.View=new DesktopOptions {Groups=v.Groups};
                prefs.Sound=prefs.Speech=false;
                SetDesktopPopup(true);prefs.Scope=1;prefs.Seconds=10;prefs.Action=0;
                DisposeTray();ApplyDisplay();HeaderLayout();Save();Navigate(3);
            },"Light"));
            return true;
        }
    }
}
