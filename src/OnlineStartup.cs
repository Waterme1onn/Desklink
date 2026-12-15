using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        bool exitRequested, restoring;
        bool closeNotice;
        bool CloseToTray=LocalSecrets.Get("close-to-tray")!="off";
        NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        ToolStripItem trayStatus;
        System.Windows.Forms.Timer showTimer, restoreTimer;

        internal void Background(bool startHidden, EventWaitHandle bell, bool restoreSession=true)
        {
            if(restoreSession)LoadStartupView();
            trayIcon=Brand.Icon(16);
            tray=new NotifyIcon {Icon=trayIcon,Text="Desklink"};
            tray.DoubleClick+=(s,e)=>Reveal();
            tray.ContextMenuStrip=new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("打开 Desklink",null,(s,e)=>Reveal());
            trayStatus=tray.ContextMenuStrip.Items.Add("运行中");
            trayStatus.Enabled=false;
            trayStop=tray.ContextMenuStrip.Items.Add("断开控制",null,async(s,e)=>await DisconnectSession());
            tray.ContextMenuStrip.Items.Add(new ToolStripSeparator());
            tray.ContextMenuStrip.Items.Add("退出 Desklink",null,(s,e)=>ExitNow());
            RefreshTray();
            tray.Visible=true;
            showTimer=new System.Windows.Forms.Timer {Interval=350};
            showTimer.Tick+=(s,e)=>{if(bell.WaitOne(0))Reveal();};
            showTimer.Start();
            restoreTimer=new System.Windows.Forms.Timer {Interval=15000};
            restoreTimer.Tick+=async (s,e)=>await RestoreLogin();
            Shown+=async (s,e)=>{
                if(startHidden && LocalSecrets.Get("startup-tray")!="off")Hide();
                if(restoreSession) {
                    StartHostMonitor();
                    restoreTimer.Start();
                    await RestoreLogin();
                }
            };
            FormClosing+=(s,e)=>{
                if(!exitRequested && e.CloseReason==CloseReason.UserClosing) {
                    if(!CloseToTray)return;
                    e.Cancel=true;Hide();
                    if(!closeNotice && tray!=null) {
                        closeNotice=true;
                        tray.ShowBalloonTip(4000,"Desklink 仍在运行","双击通知区域里的 Desklink 图标可重新打开。",ToolTipIcon.Info);
                    }
                }
            };
        }
        void RefreshTray()
        {
            if(tray==null)return;
            string state=HasSession?SessionTitle:restoringView?"正在恢复登录":user==null?"未登录":LocalSecrets.Get("receive")=="off"?"自动接入已关闭":
                receive&&signalUp?"在线 · 可接入":"运行中 · 等待接入";
            tray.Text="Desklink · "+state;
            trayStatus.Text=state;
            trayStop.Visible=HasSession;trayStop.Enabled=!ending;trayStop.Text=sessionStop.Text;
        }
        void Reveal()
        {
            if(!Visible)Show();
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Activate();
            OfferAvailableUpdate();
        }
        void ExitNow(){exitRequested=true;Close();}
        internal void NotifyUpdateFailure()
        {
            tray.ShowBalloonTip(5000,"更新未完成","已重新打开 Desklink，请稍后再检查更新。",ToolTipIcon.Warning);
        }
        async Task RestoreLogin()
        {
            if(restoring || IsDisposed || busy || assisting)return;
            var token=LocalSecrets.Get("session");
            if(token==null) {restoreTimer.Stop();return;}
            restoring=true;
            try {
                if(user==null){
                    accounts.RestoreCookie(token);
                    var restored=await accounts.Session();
                    if(busy || IsDisposed)return;
                    if(restored==null) {
                        LocalSecrets.Clear("session");restoreTimer.Stop();await ResetAccount();return;
                    }
                    if(startupView!=null && startupView.account.uid!=restored.uid)ShowDevices(new Device[0]);
                    user=restored;
                    startupView=null;
                }
                busy=true;
                try {await ConnectOnLogin();}
                finally {busy=false;}
                restoringView=false;
                RefreshAccessSurface();
                restoreTimer.Stop();
            } catch(Exception) {status.Text="账号服务暂时无法连接，稍后会自动重试。";}
            finally {restoring=false;}
        }
        async Task ConnectOnLogin()
        {
            account.Text=user.username;
            account.Visible=true;
            account.Enabled=true;
            string accessError=null;
            if(LocalSecrets.Get("receive")!="off") {
                status.Text="正在准备本机接入组件…";
                try {await Task.Run(()=>HostLifetime.Prepare());if(LocalSecrets.Get("assist-cleanup")!=null){await RevokeInvites();LocalSecrets.Clear("assist-cleanup");}}
                catch(Exception e) {accessError=e.GetBaseException().Message;}
            }
            if(IsDisposed)return;
            await RegisterThisComputer();
            if(accessError!=null)status.Text=accessError;
        }
        void DisposeBackground()
        {
            if(showTimer!=null)showTimer.Dispose();
            if(restoreTimer!=null)restoreTimer.Dispose();
            if(hostMonitor!=null)hostMonitor.Dispose();
            if(hostAdmin!=null){hostAdmin.Dispose();hostAdmin=null;}
            if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
            if(trayIcon!=null){trayIcon.Dispose();trayIcon=null;}
        }
    }
}
