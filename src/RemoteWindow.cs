using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DeskLink
{
    // Keep SDL as a native top-level window so it owns its keyboard focus.
    internal sealed partial class RemoteWindow : IDisposable
    {
        readonly string target;
        string resolution,screenStatus="";
        internal void ScreenStatus(string size,string state){
            resolution=size.Replace("x","×");
            screenStatus=state;
            RefreshOverlay();
            MoveOverlay();
        }
        readonly int targetFps;
        readonly SessionOverlay overlay;
        IntPtr video;
        IntPtr locationHook, minimizeHook, destroyHook;
        readonly WindowEvent windowMoved;
        int latency, receivedFps;
        bool hasSample;
        readonly bool tunnel;
        Point overlayPosition=ReadOverlayPosition(LocalSecrets.Get("overlay-position"));
        bool overlayEnabled=true;
        internal event Action Disconnect;
        internal event Action OverlayVisibilityChanged;
        internal event Action SettingsRequested,FilesRequested;

        internal RemoteWindow(string target,Profile profile,bool tunnel,bool stats)
        {
            this.target=target;
            this.tunnel=tunnel;
            resolution=profile.Resolution.Replace("x","×");
            targetFps=profile.Fps;
            overlay=new SessionOverlay(stats);
            windowMoved=(hook,eventType,window,obj,child,thread,time)=>{
                if(window!=video || obj!=0 || child!=0)return;
                if(eventType==0x8001){ReleaseKeys();if(Disconnect!=null)Disconnect();}
                else MoveOverlay();
            };
            overlay.Toggle.Click+=(s,e)=>{overlay.Expanded=!overlay.Expanded;RefreshOverlay();MoveOverlay();};
            overlay.HideButton.Click+=(s,e)=>SetOverlayEnabled(false);
            overlay.Reopen.Click+=(s,e)=>SetOverlayEnabled(true);
            overlay.Files.Click+=(s,e)=>{if(FilesRequested!=null)FilesRequested();};
            overlay.Settings.Click+=(s,e)=>{if(SettingsRequested!=null)SettingsRequested();};
            overlay.Dragged+=OverlayDragged;
            overlay.Full.Click+=(s,e)=>ToggleFullscreen();
            overlay.Shortcut+=key=>{
                if(video==IntPtr.Zero || GetForegroundWindow()!=video)return;
                if(key==Keys.H)SetOverlayEnabled(!overlayEnabled);
                if(key==Keys.F11 || (key==Keys.Escape && fullscreen))ToggleFullscreen();
            };
            overlay.DragFinished+=()=>{
                try {LocalSecrets.Save("overlay-position",overlayPosition.X+","+overlayPosition.Y);}
                catch(Exception error){Debug.WriteLine(error.Message);}
            };
        }
        internal bool Streaming {get{return video!=IntPtr.Zero && IsWindow(video);}}
        internal bool OverlayEnabled {get{return overlayEnabled;}}
        internal IWin32Window DialogOwner {get{return new Owner(video);}}
        internal void SetOverlayEnabled(bool enabled)
        {
            if(overlayEnabled==enabled)return;
            overlayEnabled=enabled;
            overlay.SetCollapsed(!enabled);
            RefreshOverlay();
            MoveOverlay();
            if(OverlayVisibilityChanged!=null)OverlayVisibilityChanged();
        }
        internal int TargetMbps;
        int? videoKbps;
        internal void UpdateMetrics(int rtt,int? fps,int? kbps)
        {
            if(latency==rtt && hasSample==fps.HasValue && (!hasSample || receivedFps==fps.Value) && videoKbps==kbps)return;
            videoKbps=kbps;
            latency=rtt;hasSample=fps.HasValue;receivedFps=fps.GetValueOrDefault();
            RefreshOverlay();
            MoveOverlay();
        }
        void RefreshOverlay()
        {
            if(!overlayEnabled)return;
            string route=tunnel?"P2P":"直连";
            if(latency>0)route+=" · "+latency+" ms";
            var detail="目标  "+resolution+" · "+targetFps+" FPS\n码率  "+TargetMbps+" Mbps";
            if(tunnel)detail+="\n接收  "+(hasSample?receivedFps+" FPS":"—")+
                (videoKbps.HasValue?" · "+(videoKbps.Value/1000.0).ToString("0.0")+" Mbps":"");
            overlay.SetText(route+screenStatus,detail);
        }
        internal void CheckVideo(Process process,bool hidePrompts=true)
        {
            if(Streaming)return;
            IntPtr stream=IntPtr.Zero;
            EnumWindows((window,data)=>{
                uint pid;
                GetWindowThreadProcessId(window,out pid);
                if(pid!=process.Id || !IsWindowVisible(window))return true;
                if(hidePrompts && HideEngineWindow(window))return true;
                var type=new StringBuilder(64);
                GetClassName(window,type,type.Capacity);
                if(!type.ToString().StartsWith("SDL",StringComparison.Ordinal))return true;
                var title=new StringBuilder(256);
                GetWindowText(window,title,title.Capacity);
                if(!title.ToString().EndsWith(" - Moonlight",StringComparison.Ordinal))return true;
                stream=window;
                return false;
            },IntPtr.Zero);
            if(stream!=IntPtr.Zero)Attach(stream);
        }
        internal void Attach(IntPtr window)
        {
            ReleaseHooks();
            video=window;
            WatchFocus();
            uint process;
            uint thread=GetWindowThreadProcessId(video,out process);
            const uint locationChanged=0x800B;
            locationHook=SetWinEventHook(locationChanged,locationChanged,IntPtr.Zero,windowMoved,process,thread,0);
            minimizeHook=SetWinEventHook(0x16,0x17,IntPtr.Zero,windowMoved,process,thread,0);
            destroyHook=SetWinEventHook(0x8001,0x8001,IntPtr.Zero,windowMoved,process,thread,0);
            SetWindowText(video,"Desklink · "+target);
            uint foreground;
            GetWindowThreadProcessId(GetForegroundWindow(),out foreground);
            using(var own=Process.GetCurrentProcess()) {
                if(foreground==process || foreground==(uint)own.Id) {
                    if(!SetForegroundWindow(video))SetWindowPos(video,IntPtr.Zero,0,0,0,0,0x4013);
                }
            }
            RefreshOverlay();
            MoveOverlay();
        }
        internal static void AllowClientActivation(int processId){AllowSetForegroundWindow((uint)processId);}
        const int PlacementScale=10000;
        const int OverlayInset=12;
        internal static Point ReadOverlayPosition(string saved)
        {
            var parts=(saved??"").Split(',');
            int x,y;
            return parts.Length==2 && Int32.TryParse(parts[0],out x) && Int32.TryParse(parts[1],out y) &&
                x>=0 && x<=PlacementScale && y>=0 && y<=PlacementScale?new Point(x,y):new Point(PlacementScale,0);
        }
        bool TryGetOverlayArea(out Rectangle area)
        {
            area=Rectangle.Empty;
            if(!Streaming || IsIconic(video) || !IsWindowVisible(video))return false;
            Rect bounds;
            Point point=Point.Empty;
            if(!GetClientRect(video,out bounds) || !ClientToScreen(video,ref point))return false;
            area=new Rectangle(point.X+OverlayInset,point.Y+OverlayInset,
                Math.Max(0,bounds.Right-overlay.Width-2*OverlayInset),
                Math.Max(0,bounds.Bottom-overlay.Height-2*OverlayInset));
            return true;
        }
        internal static Point OverlayLocation(Rectangle area,Point preference)
        {
            return new Point(area.X+(int)Math.Round(area.Width*preference.X/(double)PlacementScale),
                area.Y+(int)Math.Round(area.Height*preference.Y/(double)PlacementScale));
        }
        void OverlayDragged(Point desired)
        {
            Rectangle area;
            if(!TryGetOverlayArea(out area))return;
            int x=area.Width==0?overlayPosition.X:(int)Math.Round(PlacementScale*(double)(desired.X-area.X)/area.Width);
            int y=area.Height==0?overlayPosition.Y:(int)Math.Round(PlacementScale*(double)(desired.Y-area.Y)/area.Height);
            overlayPosition=new Point(Math.Max(0,Math.Min(PlacementScale,x)),Math.Max(0,Math.Min(PlacementScale,y)));
            MoveOverlay();
        }
        void MoveOverlay()
        {
            Rectangle area;
            if(!TryGetOverlayArea(out area)){
                if(overlay.Visible)overlay.Hide();
                return;
            }
            var location=overlayEnabled?OverlayLocation(area,overlayPosition):
                new Point(area.Right+OverlayInset-2,area.Top+area.Height/2);
            if(overlay.Location!=location)overlay.Location=location;
            if(!overlay.Visible)overlay.Show(new Owner(video));
        }
        internal bool RequestCloseVideo()
        {
            return Streaming && PostMessage(video,0x0010,IntPtr.Zero,IntPtr.Zero);
        }
        public void Dispose()
        {
            ReleaseHooks();
            video=IntPtr.Zero;
            overlay.Dispose();
        }
        void ReleaseHooks()
        {
            StopWatchingFocus();
            if(locationHook!=IntPtr.Zero)UnhookWinEvent(locationHook);
            if(minimizeHook!=IntPtr.Zero)UnhookWinEvent(minimizeHook);
            if(destroyHook!=IntPtr.Zero)UnhookWinEvent(destroyHook);
            locationHook=minimizeHook=destroyHook=IntPtr.Zero;
        }

        internal sealed class EngineWindowFilter : IDisposable
        {
            readonly WindowEvent callback;
            readonly IntPtr hook;
            internal EngineWindowFilter(Process process)
            {
                callback=(handle,evt,window,obj,child,thread,time)=>{
                    if(window!=IntPtr.Zero && obj==0 && child==0)HideEngineWindow(window);
                };
                const uint shown=0x8002;
                hook=SetWinEventHook(shown,shown,IntPtr.Zero,callback,(uint)process.Id,0,0);
            }
            internal static bool ShowPrompt(Process process,bool show){
                bool found=false;
                EnumWindows((window,data)=>{
                    uint pid;
                    GetWindowThreadProcessId(window,out pid);
                    if(pid!=process.Id)return true;
                    var type=new StringBuilder(64);
                    GetClassName(window,type,type.Capacity);
                    if(!type.ToString().StartsWith("Qt",StringComparison.Ordinal))return true;
                    Rect rect;
                    if(!GetClientRect(window,out rect) || rect.Right<200 || rect.Bottom<100)return true;
                    var title=new StringBuilder(256);
                    if(GetWindowText(window,title,title.Capacity)==0)return true;
                    ShowWindowAsync(window,show?5:0);
                    if(show)SetForegroundWindow(window);
                    found=true;
                    return !show;
                },IntPtr.Zero);
                return found;
            }
            public void Dispose(){if(hook!=IntPtr.Zero)UnhookWinEvent(hook);}
        }
        static bool HideEngineWindow(IntPtr window)
        {
            var type=new StringBuilder(64);
            GetClassName(window,type,type.Capacity);
            if(!type.ToString().StartsWith("Qt",StringComparison.Ordinal))return false;
            ShowWindowAsync(window,0);
            return true;
        }
        sealed class Owner : IWin32Window
        {
            public IntPtr Handle {get;private set;}
            internal Owner(IntPtr handle){Handle=handle;}
        }
        delegate bool Enumerate(IntPtr window,IntPtr data);
        delegate void WindowEvent(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint thread,uint time);
        [StructLayout(LayoutKind.Sequential)] struct Rect {internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool EnumWindows(Enumerate callback,IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder type,int length);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder title,int length);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetWindowText(IntPtr window,string title);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rect bounds);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point point);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window,int command);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,WindowEvent callback,uint process,uint thread,uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    }

    internal sealed class SessionOverlay : Form
    {
        readonly Label link=new Label(), metrics=new Label();
        internal readonly Button Full=new OverlayButton();
        internal readonly Button Reopen=new OverlayButton();
        internal event Action<Keys> Shortcut;
        internal readonly Button Files=new OverlayButton(), Toggle=new OverlayButton(), Settings=new OverlayButton(), HideButton=new OverlayButton();
        internal event Action<Point> Dragged;
        internal event Action DragFinished;
        Control dragSurface;
        Point dragOffset;
        bool moved;
        internal bool Expanded;
        internal SessionOverlay(bool expanded)
        {
            Expanded=expanded;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;
            BackColor=Color.FromArgb(18,20,27);
            Opacity=.85;
            Font=new Font("Microsoft YaHei UI",9);
            link.TextAlign=metrics.TextAlign=ContentAlignment.MiddleLeft;
            link.ForeColor=Color.White;metrics.ForeColor=Color.FromArgb(215,219,235);
            Setup(Toggle,"≡","切换性能统计");
            Setup(Full,"\uE740","全屏 (F11)");
            Full.Font=new Font("Segoe MDL2 Assets",10);
            Controls.Add(Full);
            Setup(Files,"⇄","双向文件拖放");
            Setup(Settings,"⚙","会话设置");
            Setup(HideButton,"×","隐藏悬浮条");
            Setup(Reopen,"‹","显示悬浮条 (Ctrl + Alt + H)");
            Reopen.Font=new Font("Segoe UI",16,FontStyle.Bold);
            Reopen.Visible=false;
            Controls.Add(Reopen);
            Controls.AddRange(new Control[]{link,metrics,Toggle,Files,Settings,HideButton});
            foreach(var surface in new Control[]{this,link,metrics}){
                surface.Cursor=Cursors.SizeAll;
                surface.MouseDown+=(s,e)=>{
                    if(e.Button!=MouseButtons.Left)return;
                    dragSurface=surface;dragOffset=Point.Subtract(Cursor.Position,new Size(Location));
                    moved=false;surface.Capture=true;
                };
                surface.MouseMove+=(s,e)=>{
                    if(dragSurface!=surface || !surface.Capture || Dragged==null)return;
                    moved=true;
                    Dragged(Point.Subtract(Cursor.Position,new Size(dragOffset)));
                };
                surface.MouseUp+=(s,e)=>{if(dragSurface==surface){FinishDrag();surface.Capture=false;}};
                surface.MouseCaptureChanged+=(s,e)=>{if(dragSurface==surface && !surface.Capture)FinishDrag();};
            }
        }
        internal void SetCollapsed(bool collapsed)
        {
            SuspendLayout();
            foreach(Control c in Controls)c.Visible=c==Reopen?collapsed:!collapsed;
            BackColor=collapsed?Theme.AccentDark:Color.FromArgb(18,20,27);
            if(collapsed){
                ClientSize=new Size(22,44);
                Reopen.Bounds=ClientRectangle;
            }
            ResumeLayout();
        }
        void FinishDrag()
        {
            dragSurface=null;
            if(moved && DragFinished!=null)DragFinished();
            moved=false;
        }
        void Setup(Button button,string text,string description)
        {
            button.Text=text;button.AccessibleName=description;
            button.TabStop=false;button.Cursor=Cursors.Hand;
        }
        internal void SetText(string route,string detail)
        {
            link.Text=route;metrics.Text=detail;metrics.Visible=Expanded;
            int width=Math.Max(84,TextRenderer.MeasureText(route,Font).Width+8);
            var size=TextRenderer.MeasureText(detail,Font);
            ClientSize=new Size(Math.Max(width+143,Expanded?size.Width+24:0),Expanded?size.Height+40:32);
            link.SetBounds(10,3,Width-143,25);
            metrics.SetBounds(10,30,Width-18,size.Height+4);
            Full.SetBounds(Width-130,3,25,25);
            Files.SetBounds(Width-80,3,25,25);
            Toggle.SetBounds(Width-105,3,25,25);
            Settings.SetBounds(Width-55,3,25,25);
            HideButton.SetBounds(Width-30,3,25,25);
        }
        protected override CreateParams CreateParams
        {
            get {var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void WndProc(ref Message message)
        {
            if(message.Msg==0x0312 && Shortcut!=null){Shortcut((Keys)message.WParam.ToInt32());return;}
            if(message.Msg==0x21){message.Result=new IntPtr(3);return;}
            base.WndProc(ref message);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(Width<20 || Height<20)return;
            var old=Region;
            using(var path=Theme.Rounded(new Rectangle(0,0,Width,Height),8))Region=new Region(path);
            if(old!=null)old.Dispose();
        }
        sealed class OverlayButton : Button
        {
            bool hover;
            internal OverlayButton()
            {
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
                SetStyle(ControlStyles.Selectable,false);
            }
            protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent.BackColor);
                if(hover) {
                    using(var shape=Theme.Rounded(new Rectangle(1,1,Width-2,Height-2),5))
                    using(var fill=new SolidBrush(Color.FromArgb(49,53,66)))e.Graphics.FillPath(fill,shape);
                }
                TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.White,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
        }
    }
}
