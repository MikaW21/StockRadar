using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;

namespace StockRadar
{
    internal partial class Radar
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
        const int importKey=0x4106;
        readonly DispatcherTimer linkTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1200)};
        LinkWindow boundSource, areaSource;
        string selectedArea,lastDetected;
        IntPtr desktopHandle;
        HwndSource hotkeySource;
        int linkRevision;
        uint previousClip;
        bool keyActive,readingLink,picking;
        void SetupIntegration()
        {
            importRoster=roster.ToDictionary(r=>r.Code,r=>r.Name);
            Btn("Import").Content=WithIcon("M12,3 V15 M7,10 L12,15 L17,10 M4,15 V20 H20 V15","一键导入","White",false,16);
            WindowChrome.SetIsHitTestVisibleInChrome(Btn("Import"),true);
            Bind("Import",OpenImport);
            Window.AllowDrop=true;
            Window.PreviewDragOver+=(s,e)=>{
                if(CanImportDrop() && e.Data.GetDataPresent(DataFormats.FileDrop)){
                    e.Effects=DragDropEffects.Copy;e.Handled=true;
                }
            };
            Window.PreviewDrop+=(s,e)=>{
                if(!CanImportDrop() || !e.Data.GetDataPresent(DataFormats.FileDrop))return;
                e.Handled=true;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length==0)return;
                OpenImportFiles(files);
            };
            if(prefs.Custom)return;
            linkTimer.Tick+=delegate{DetectLinked(false);};
            Window.SourceInitialized+=delegate{
                desktopHandle=new WindowInteropHelper(Window).Handle;
                hotkeySource=HwndSource.FromHwnd(desktopHandle);
                hotkeySource.AddHook(LinkKeyMessage);
                ResetLinkSession();
            };
            Window.Closed+=delegate{
                ResetLinkSession();
                if(hotkeySource!=null && !hotkeySource.IsDisposed)hotkeySource.RemoveHook(LinkKeyMessage);
            };
        }
        internal void OpenImportFiles(string[] files)
        {
            if(!CanImportDrop())return;
            CloseOverlay();
            var form=new ImportPanel(this);
            form.Show(false,null,null,false);
            form.ReadFiles(files);
        }
        bool CanImportDrop()
        {
            return prefs.Links.Files && !Find<Grid>("AddDialog").IsVisible &&
                (!Find<Grid>("Overlay").IsVisible || Find<Grid>("Overlay").Children.OfType<Border>()
                    .Any(b=>b.Child is Grid && ((Grid)b.Child).Name=="StockImport"));
        }
        IntPtr LinkKeyMessage(IntPtr hwnd,int msg,IntPtr id,IntPtr param,ref bool handled)
        {
            if(msg==0x312 && id.ToInt32()==importKey && keyActive){
                handled=true;
                Window.Dispatcher.BeginInvoke(new Action(()=>DetectLinked(true)));
            }
            return IntPtr.Zero;
        }
        void ResetLinkSession()
        {
            ++linkRevision;
            lastDetected=null;
            linkTimer.Stop();
            if(linkWindow!=null)linkWindow.Close();
            if(keyActive){UnregisterHotKey(desktopHandle,importKey);keyActive=false;}
            if(closed || prefs.Custom || !Real || desktopHandle==IntPtr.Zero)return;
            var v=prefs.Links;
            if(!Permitted(boundSource)){boundSource=null;}
            if(!v.Region || !Permitted(areaSource)){selectedArea=null;areaSource=null;}
            previousClip=GetClipboardSequenceNumber();
            if(v.Shortcut){
                keyActive=RegisterHotKey(desktopHandle,importKey,0x4003,new uint[]{0x41,0x53,0x49}[v.Key]);
                if(!keyActive){
                    v.Shortcut=false; Save(); Say("快捷键注册失败，请换一个组合后重新开启");
                    if(page==3 && settingsTab==4)Window.Dispatcher.BeginInvoke(new Action(()=>{if(page==3)Navigate(3);}));
                }
            }
            if(v.Auto || v.Follow || v.ClipboardWatch)linkTimer.Start();
        }

        async Task<string> SelectArea(LinkWindow from)
        {
            if(!Permitted(from) || !LinkReader.IsValid(from))return "";
            int revision=++linkRevision;
            picking=true;
            try{
                Window.Hide();
                SetForegroundWindow(from.Handle);
                await Task.Delay(230);
                if(closed || !LinkReader.IsValid(from) || revision!=linkRevision)return "";
                var area=RegionReader.Pick(from.Handle);
                if(string.IsNullOrEmpty(area) || !LinkReader.IsValid(from))return "";
                var raw=await Task.Run(()=>RegionReader.Read(from.Handle,area));
                if(closed || revision!=linkRevision || !LinkReader.IsValid(from))return "";
                if(!string.IsNullOrWhiteSpace(raw)){
                    boundSource=from;
                    areaSource=from;
                    selectedArea=area;
                    lastDetected=null;
                }
                return raw;
            }finally{picking=false;if(!closed)RestoreDesktop();}
        }

        bool InFront(LinkWindow w)
        {
            return Permitted(w) && GetForegroundWindow()==w.Handle && LinkReader.IsValid(w);
        }
        async void DetectLinked(bool shortcut)
        {
            if(closed || !Real || prefs.Custom || picking || paused || Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible)return;
            if(readingLink){if(shortcut)LinkHint("正在识别，请稍后重试");return;}
            var opt=prefs.Links;
            uint seq=GetClipboardSequenceNumber();
            bool copied=seq!=previousClip && opt.ClipboardWatch;
            previousClip=seq;
            if(!shortcut && (linkedLocked || !copied && !opt.Auto && !opt.Follow))return;
            var from=ManualTarget();
            if(!InFront(from)){
                if(shortcut)LinkHint("请先在允许的看盘窗口选中股票");
                return;
            }
            bool screen=false;
            int revision=linkRevision;
            readingLink=true;
            try{
                string text=null;
                if(copied && !shortcut){
                    uint owner;
                    GetWindowThreadProcessId(GetClipboardOwner(),out owner);
                    if(owner!=from.ProcessId || GetClipboardSequenceNumber()!=seq)return;
                    text=Clipboard.GetText();
                    if(GetClipboardSequenceNumber()!=seq || string.IsNullOrWhiteSpace(text) || text.Length>2000000)return;
                }else{
                    if(opt.Method!=2 && opt.Selection){
                        var read=await LinkReader.ReadAsync(from);
                        text=read.Text;
                    }
                    if(string.IsNullOrEmpty(text) && opt.Method!=1 && opt.Region && areaSource!=null &&
                        areaSource.Handle==from.Handle && InFront(areaSource) && !string.IsNullOrEmpty(selectedArea)){
                        screen=true;
                        string area=selectedArea;
                        text=await Task.Run(()=>RegionReader.Read(from.Handle,area));
                    }
                }
                if(!string.IsNullOrWhiteSpace(text)){
                    var catalog=importRoster;
                    ImportResult parsed;
                    if(!copied && !screen && catalog.ContainsKey(text)){
                        parsed=new ImportResult();parsed.Symbols.Add(text);
                    }else parsed=await Task.Run(()=>ImportParser.Parse(text,catalog));
                    if(revision!=linkRevision || closed || paused || !Real || !InFront(from) ||
                        Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible)return;
                    if(parsed.Symbols.Count>1 && copied && !shortcut){
                        OfferList(parsed);
                        return;
                    }
                    if(parsed.Symbols.Count==1 && (!screen || parsed.Duplicates+parsed.Rejected==0)){
                        var code=parsed.Symbols[0];
                        if(!shortcut && !copied && (lastDetected==code || linkedLocked))return;
                        lastDetected=code;
                        // An OCR match or a row containing ambiguous extra values is always reviewed.
                        int action=(screen || parsed.Rejected>0)?0:!shortcut && !copied && !opt.Auto?3:opt.Action;
                        if(!opt.Follow && (action==1 || action==2)){
                            string status=StoreLinked(code,action==2);
                            if(shortcut || status.Contains("失败") || status.Contains("已满"))LinkHint(ImportName(code)+" · "+status);
                            else Say(ImportName(code)+" · "+status);
                        }
                        else PresentLinked(code,action,screen?"框选识别 · 请核对":ShortName(from.ProcessName));
                        return;
                    }
                }
                if(shortcut)LinkHint("未读到单只股票，请用一键导入选择窗口或框选代码");
            }catch(Exception ex){
                if(shortcut && revision==linkRevision && !closed)LinkHint(ex.GetBaseException().Message);
            }finally{readingLink=false;}
        }
        void LinkHint(string msg)
        {
            if(closed)return;
            if(Window.IsActive){Say(msg);return;}
            var box=H();
            var popup=Tool("StockRadar · 导入提示",376,83,box);
            var text=Txt(msg,13,Ink);text.MaxWidth=319;text.TextWrapping=TextWrapping.Wrap;box.Children.Add(text);
            popup.Left=SystemParameters.WorkArea.Left+15;popup.Top=SystemParameters.WorkArea.Top+18;
            popup.Show();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
            timer.Tick+=delegate{timer.Stop();popup.Close();};timer.Start();
        }
    }
}
