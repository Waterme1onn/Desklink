using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskLink
{
    // Visible local session notice. Never block keyboard or pointer input.
    internal sealed class PrivacyScreen : Form
    {
        const uint Exclude=0x11;
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
        internal static bool Supported {get{return Environment.OSVersion.Version.Build>=19041;}}
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x080800A0;return p;} // no activate, layered, tool window, click through
        }
        internal PrivacyScreen(Rectangle area){
            Text="Desklink · 远程控制中";
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;TopMost=true;BackColor=Color.Black;Bounds=area;
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            using(var title=new Font("Microsoft YaHei UI",15,FontStyle.Bold))
            using(var note=new Font("Microsoft YaHei UI",11)){
                var center=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter;
                TextRenderer.DrawText(e.Graphics,Text,title,new Rectangle(0,Height/2-44,Width,40),Color.White,center);
                TextRenderer.DrawText(e.Graphics,"按 Ctrl + Alt + Shift + F9 恢复显示并断开",note,
                    new Rectangle(0,Height/2+5,Width,34),Color.LightSteelBlue,center);
            }
        }
        internal bool ShowNotice(){
            if(!Supported || !SetLayeredWindowAttributes(Handle,0,255,2) || !SetWindowDisplayAffinity(Handle,Exclude))return false;
            Show();Update();return Ready;
        }
        internal bool Ready{
            get{uint flags;return Visible && IsHandleCreated && TopMost && WindowState==FormWindowState.Normal &&
                GetWindowDisplayAffinity(Handle,out flags) && flags==Exclude;}
        }
    }

    internal sealed partial class Desk
    {
        PrivacyScreen[] notices;
        Timer coverTimer;
        long noticeDeadline;
        bool noticeRequested;
        void ClearNotices(){
            if(coverTimer!=null){coverTimer.Dispose();coverTimer=null;}
            if(notices!=null)foreach(var window in notices)window.Dispose();
            notices=null;noticeRequested=false;
        }
        bool NoticesReady(){
            var screens=Screen.AllScreens;
            return notices!=null && notices.Length==screens.Length && notices.All(w=>w.Ready && screens.Any(s=>s.Bounds==w.Bounds));
        }
        void CheckNotices(){
            if(!noticeRequested)return;
            if(System.Diagnostics.Stopwatch.GetTimestamp()>=noticeDeadline || (notices!=null && !NoticesReady())){
                StopCover();
            }
        }
        void StopCover(){
            displayRevoked=true;ReleaseDisplay();RefreshSession();
            if(hostBusy && !ending && !IsDisposed)BeginInvoke(new Action(async()=>{
                if(hostBusy && displayRevoked && !ending)await DisconnectSession();
            }));
        }
        void PrepareNotices(){
            if(displayRequested)ReleaseDisplay();
            if(displayRevoked || !PrivacyScreen.Supported || !RegisterHotKey(Handle,RestoreShortcut,0x4007,(uint)Keys.F9)){
                SendDisplay("size|0|0");return;
            }
            displayRequested=noticeRequested=true;
            noticeDeadline=System.Diagnostics.Stopwatch.GetTimestamp()+75L*System.Diagnostics.Stopwatch.Frequency;
            coverTimer=new Timer{Interval=500};
            coverTimer.Tick+=(s,e)=>CheckNotices();coverTimer.Start();
            var size=Screen.PrimaryScreen.Bounds.Size;
            SendDisplay("size|"+size.Width+"|"+size.Height);
        }
        void HoldNotices(){
            if(!noticeRequested || !peerVideo || displayRevoked)return;
            CheckNotices();
            if(!noticeRequested)return;
            try{
                if(notices==null){
                    notices=Screen.AllScreens.Select(s=>new PrivacyScreen(s.Bounds)).ToArray();
                    if(notices.Length==0 || !notices.All(w=>w.ShowNotice())){StopCover();return;}
                }
                noticeDeadline=System.Diagnostics.Stopwatch.GetTimestamp()+7L*System.Diagnostics.Stopwatch.Frequency;
                if(!displayEngaged){displayEngaged=true;RefreshSession();}
                SendDisplay("covered");
            }catch(Exception){StopCover();}
        }
    }
}
