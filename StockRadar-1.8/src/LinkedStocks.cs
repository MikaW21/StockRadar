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
        readonly DispatcherTimer linkTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
        readonly LinkStability pendingLink=new LinkStability();
        readonly System.Diagnostics.Stopwatch linkClock=System.Diagnostics.Stopwatch.StartNew();
        LinkWindow boundSource, areaSource,lastSource;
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
        internal void LinkLockChanged()
        {
            ++linkRevision;
            pendingLink.Clear();
            lastDetected=null;
            lastSource=null;
            previousClip=prefs.Links.ClipboardWatch && !prefs.Custom && Real && !closed?GetClipboardSequenceNumber():0;
            RefreshLinkStatus();
        }
        void ResetLinkSession()
        {
            LinkLockChanged();
            linkTimer.Stop();
            if(linkWindow!=null)linkWindow.Close();
            if(keyActive){UnregisterHotKey(desktopHandle,importKey);keyActive=false;}
            var v=prefs.Links;
            if(!Permitted(boundSource)){boundSource=null;}
            if(!v.Region || !Permitted(areaSource)){selectedArea=null;areaSource=null;}
            LinkStatus("");
            if(closed || prefs.Custom || !Real || desktopHandle==IntPtr.Zero)return;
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
            pendingLink.Clear();
            int revision=++linkRevision;
            picking=true;
            try{
                Window.Hide();
                SetForegroundWindow(from.Handle);
                await Task.Delay(230);
                if(closed || !InFront(from) || revision!=linkRevision)return "";
                var area=RegionReader.Pick(from.Handle);
                if(string.IsNullOrEmpty(area) || !LinkReader.IsValid(from))return "";
                var raw=await Task.Run(()=>RegionReader.Read(from.Handle,area));
                if(closed || revision!=linkRevision || !LinkReader.IsValid(from))return "";
                if(!string.IsNullOrWhiteSpace(raw) && raw.IndexOfAny(new[]{'\n','\r'})<0){
                    boundSource=from;
                    areaSource=from;
                    selectedArea=area;
                    lastDetected=null;
                    LinkStatus("已绑定代码区域。移动窗口后仍可用，调整尺寸后请重新框选。");
                }else if(!string.IsNullOrWhiteSpace(raw)){
                    areaSource=null;selectedArea=null;
                    LinkStatus("已读取多行代码，仅用于核对导入。跟随看盘请单独框选一只股票。");
                }
                return raw;
            }finally{picking=false;if(!closed)RestoreDesktop();}
        }

        bool InFront(LinkWindow w)
        {
            return LinkReader.Allowed(w,prefs.Links,boundSource) && GetForegroundWindow()==w.Handle && LinkReader.IsValid(w);
        }
        async Task<LinkReadResult> ReadLinkedSource(LinkWindow from,bool testing=false)
        {
            var opt=prefs.Links;
            var miss=new LinkReadResult{Message="请开启「选中股票」或绑定单只代码区域。"};
            int revision=linkRevision;
            if(!Permitted(from) || !LinkReader.IsValid(from))return new LinkReadResult{Message="来源不可用，请恢复看盘窗口并重新选择。"};
            if(opt.Method==3)return opt.Selection?LinkReader.Caption(from):miss;
            if(opt.Method!=2 && opt.Selection){
                miss=await LinkReader.ReadAsync(from);
                if(miss.Text.Length>0)return miss;
            }
            if(opt.Method==1)return opt.Selection?miss:new LinkReadResult{Message="请先开启「选中股票」。"};
            if(!opt.Region || !LinkReader.Same(areaSource,from) || string.IsNullOrEmpty(selectedArea))
                return opt.Method==2?new LinkReadResult{Message="请在「一键导入」中启用并框选此窗口的单只代码。"}:miss;
            if(closed || revision!=linkRevision || !LinkReader.IsValid(from) || !testing && !InFront(from))return miss;
            string area=selectedArea;
            try{
                var raw=await Task.Run(()=>RegionReader.ReadFollow(from,area,testing));
                var symbol=LinkReader.SingleCode(raw);
                if(symbol==null || raw.IndexOfAny(new[]{'\n','\r'})>=0)
                    return new LinkReadResult{Message="区域未读到唯一股票，请只框单行六位代码。"};
                return new LinkReadResult{Text=symbol,Review=true,Channel="框选识别",Message="框选识别仅供核对。"};
            }
            catch(InvalidOperationException ex){return new LinkReadResult{Message=ex.Message};}
        }
        bool LinkBusy()
        {
            return closed || !Real || prefs.Custom || picking || paused || linkedLocked ||
                Find<Grid>("Overlay").IsVisible || Find<Grid>("AddDialog").IsVisible;
        }
        async void DetectLinked(bool shortcut)
        {
            if(LinkBusy()){
                pendingLink.Clear();
                if(!closed && !prefs.Custom && prefs.Links.ClipboardWatch)previousClip=GetClipboardSequenceNumber();
                if(shortcut && !closed)LinkHint(linkedLocked?"跟随窗口已锁定，请先解除锁定。":paused?"监控已暂停，请先继续监控。":"请先完成当前操作。");
                return;
            }
            if(readingLink){if(shortcut)LinkHint("正在识别，请稍后重试");return;}
            var opt=prefs.Links;
            uint seq=opt.ClipboardWatch?GetClipboardSequenceNumber():0;
            bool copied=!shortcut && opt.ClipboardWatch && seq!=previousClip;
            previousClip=seq;
            if(!shortcut && !copied && !opt.Auto && !opt.Follow)return;
            var from=boundSource??LinkReader.Foreground(opt);
            if(!InFront(from)){
                pendingLink.Clear();
                if(shortcut)LinkHint("请先在允许的看盘窗口选中股票");
                return;
            }
            int revision=linkRevision;
            readingLink=true;
            try{
                bool automatic=!copied && !shortcut;
                if(!automatic)pendingLink.Clear();
                string code;
                LinkReadResult read;
                if(copied){
                    uint owner;
                    GetWindowThreadProcessId(GetClipboardOwner(),out owner);
                    if(owner!=from.ProcessId || GetClipboardSequenceNumber()!=seq)return;
                    var text=Clipboard.GetText();
                    if(GetClipboardSequenceNumber()!=seq || string.IsNullOrWhiteSpace(text) || text.Length>2000000)return;
                    var catalog=importRoster;
                    var parsed=await Task.Run(()=>LinkReader.PrivateText(text)?null:ImportParser.Parse(text,catalog));
                    if(parsed==null || revision!=linkRevision || LinkBusy() || !InFront(from) || GetClipboardSequenceNumber()!=seq)return;
                    if(parsed.Symbols.Count>1){OfferList(parsed);return;}
                    if(parsed.Symbols.Count==0)return;
                    code=parsed.Symbols[0];
                    read=new LinkReadResult{Text=code,Channel="复制",Review=parsed.Rejected>0 || text.Length>2048 || LinkReader.SingleCode(text)!=code};
                }else{
                    read=await ReadLinkedSource(from);
                    if(revision!=linkRevision || LinkBusy() || !InFront(from)){pendingLink.Clear();return;}
                    code=read.Text;
                }
                if(string.IsNullOrEmpty(code) || !importRoster.ContainsKey(code)){
                    pendingLink.Clear();
                    var message=string.IsNullOrEmpty(code)?read.Message:"代码不在当前沪深北 A 股名单中，请核对。";
                    LinkStatus(message,true);
                    if(shortcut)LinkHint(message);
                    return;
                }
                if(automatic && (!pendingLink.Confirm(from,code,read,linkClock.ElapsedMilliseconds) ||
                    lastDetected==code && LinkReader.Same(from,lastSource)))return;
                lastDetected=code;lastSource=from;
                string source=LinkReader.SourceName(from)+" · "+read.Channel+(read.Review?" · 请核对":"");
                LinkStatus(source+"  "+ImportName(code)+"  "+code.ToUpperInvariant(),read.Review);
                // Conflicting, partial and OCR matches never mutate the watchlists.
                int action=read.Review?0:automatic && !opt.Auto?3:opt.Action;
                if(!opt.Follow && (action==1 || action==2)){
                    string status=StoreLinked(code,action==2);
                    if(shortcut || status.Contains("失败") || status.Contains("已满"))LinkHint(ImportName(code)+" · "+status);
                    else Say(ImportName(code)+" · "+status);
                }
                else PresentLinked(code,action,source);
            }catch(Exception){
                pendingLink.Clear();
                if(revision==linkRevision && !closed){
                    const string message="识别暂时失败，请检查窗口权限或改用导入文件。";
                    LinkStatus(message,true);
                    if(shortcut)LinkHint(message);
                }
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
