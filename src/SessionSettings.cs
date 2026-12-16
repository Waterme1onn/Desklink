using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        sealed class Playback
        {
            internal string Host,Executable,Folder,ProfilePreference;
            internal bool Tunnel,Sound,Compatible;
            internal Profile Profile,Wire;
            internal int Mbps;
        }
        Playback playback;
        bool playSound=LocalSecrets.Get("stream-sound")!="off";
        bool lockAfter=LocalSecrets.Get("stream-lock")=="on";
        bool lockWhenPeerLeaves;
        Version peerVersion;
        bool PeerSupportsLock {get{return peerSession!=null && peerVersion!=null && peerVersion>=new Version(0,2,12);}}
        [DllImport("user32.dll",SetLastError=true)] static extern bool LockWorkStation();

        void ConfigureRemoteWindow()
        {
            var window=sessionWindow;
            window.FilesRequested+=()=>{
                if(exchange!=null)exchange.Pass("mode");
                else DeskDialog.Prompt(window.DialogOwner,"文件传输","同账号两台电脑都需使用 0.3.6 或更高版本，并保持资源管理器运行。","知道了",false);
            };
            window.Disconnect+=async()=>{if(sessionWindow==window)await DisconnectSession();};
            window.OverlayVisibilityChanged+=RefreshSession;
            window.SettingsRequested+=async()=>await Busy(ShowSessionSettings);
        }
        void SendLockPreference()
        {
            try {peer.PairMessage("lock-after",peerSession,lockAfter?"on":"off");}
            catch(System.IO.IOException) {status.Text="锁屏设置暂未同步到被控电脑。";}
        }
        async Task ShowSessionSettings()
        {
            var window=sessionWindow;
            var active=playback;
            if(window==null || !window.Streaming || active==null || ending)return;
            var selected=active.Profile;
            bool canLock=PeerSupportsLock;
            bool restart=false;
            using(var dialog=new DeskDialog("会话设置","切换被控屏幕显示或更改串流参数后，画面会重新打开。",648,null,width:594)) {
                var editor=new StreamControls(533,selected,active.ProfilePreference,Screen.FromHandle(window.DialogOwner.Handle).Bounds.Size,!assisting && active.Tunnel){Location=new Point(30,115)};
                var rate=editor.Rate;
                rate.SetProfile(selected,active.Mbps);
                dialog.Controls.Add(editor);
                var sound=SessionOption(dialog,"播放远程声音",active.Sound,383);
                var lockSetting=SessionOption(dialog,"会话结束后锁定被控电脑",canLock && lockAfter,424);
                lockSetting.Enabled=canLock;
                var visibility=SessionOption(dialog,"显示悬浮条",window.OverlayEnabled,472);
                var compatible=SessionOption(dialog,"兼容解码",active.Compatible,513);
                dialog.Controls.Add(DeskDialog.Copy("画面卡住时可尝试 H.264 软件解码，CPU 占用会增加。",31,541,520,20,8,false));
                if(!canLock)dialog.Controls.Add(DeskDialog.Copy("需要两端都支持，并通过同账号设备连接。",31,452,444,16,8,false));
                var apply=DeskDialog.Action("应用",true);
                apply.DialogResult=DialogResult.OK;
                dialog.Actions(apply);
                var reopen=DeskDialog.Action("重新打开画面",false);
                reopen.Size=new Size(130,39);
                reopen.Location=new Point(30,apply.Top);
                reopen.Click+=(s,e)=>{restart=true;dialog.DialogResult=DialogResult.OK;};
                dialog.Controls.Add(reopen);
                if(dialog.ShowDialog(window.DialogOwner)!=DialogResult.OK || sessionWindow!=window || ending)return;
                selected=editor.Selected;
                if(selected.Hidden && (!active.Tunnel || peerVersion==null || peerVersion<new Version(0,3,7))){
                    DeskDialog.Prompt(window.DialogOwner,"无法关闭对方显示","需要双方使用 0.3.7 或以上版本并通过同账号设备连接。","知道了",false);
                    return;
                }
                if(selected.Covered && peerVersion<new Version(0,3,9)){
                    DeskDialog.Prompt(window.DialogOwner,"请更新被控电脑","原桌面遮罩需要对方升级至 0.3.9 或以上版本。原会话仍在运行。","知道了",false);return;
                }
                if(selected.Virtual && !active.Profile.Virtual){
                    if(!await CanStream(active.Executable,active.Host,active.Folder,"Virtual Display")){
                        DeskDialog.Prompt(window.DialogOwner,"虚拟屏未就绪","请检查对方电脑的 Apollo 虚拟显示器驱动。原会话仍在运行。","知道了",false);
                        return;
                    }
                    if(sessionWindow!=window || ending)return;
                }
                if(canLock && lockAfter!=lockSetting.Selected){
                    LocalSecrets.Save("stream-lock",lockSetting.Selected?"on":"off");
                    lockAfter=lockSetting.Selected;
                    SendLockPreference();
                }
                bool show=visibility.Selected;
                if(!restart && selected==active.Profile && rate.Value==active.Mbps && sound.Selected==active.Sound && compatible.Selected==active.Compatible){window.SetOverlayEnabled(show);return;}
                if(rate.Value!=selected.Rate(active.ProfilePreference) || rate.Value!=active.Mbps) {
                    LocalSecrets.Save(selected.RateKey(active.ProfilePreference),rate.Value.ToString());
                    if(active.ProfilePreference!=null)LocalSecrets.Save(active.ProfilePreference,selected.PreferenceKey);
                    if(active.ProfilePreference==null)RefreshProfiles();
                }
                active.Mbps=rate.Value;
                LocalSecrets.Save("software-decode",compatible.Selected?"on":"off");
                active.Compatible=compatible.Selected;
                if(selected!=active.Profile) {
                    LocalSecrets.Save(active.ProfilePreference??"stream-profile",selected.PreferenceKey);
                    if(active.ProfilePreference==null){profile=selected;RefreshProfiles();}
                }
                LocalSecrets.Save("stream-sound",sound.Selected?"on":"off");
                playSound=sound.Selected;
                RefreshStreamOptions();
                active.Profile=selected;active.Sound=playSound;
                await RestartPlayback(active,show);
            }
        }
        async Task RestartPlayback(Playback active,bool show)
        {
            CloseClient();
            sessionWindow=new RemoteWindow(sessionName,active.Profile,active.Tunnel,showStats);
            ConfigureRemoteWindow();
            sessionWindow.SetOverlayEnabled(show);
            RefreshSession();
            string launchError=null;
            try {
                var window=sessionWindow;
                var wire=await PrepareDisplay(active.Profile,active.Tunnel);
                if(window!=sessionWindow || ending || IsDisposed)return;
                active.Wire=wire;LaunchPlayback();
            }
            catch(Exception error) {launchError=error.GetBaseException().Message;}
            if(launchError!=null){
                await DisconnectSession();
                if(!IsDisposed)status.Text="重新打开画面失败："+launchError;
            }
        }
        sealed class SessionSwitch : DeskButton
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Color.White);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                AccessRow.DrawSwitch(g,new Rectangle(4,3,46,26),Selected);
                if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
            }
        }
        static DeskButton SessionOption(DeskDialog dialog,string label,bool enabled,int top)
        {
            var title=DeskDialog.Copy(label,31,top+3,415,28,10,true);
            var toggle=new SessionSwitch {Selected=enabled,Location=new Point(511,top),
                Size=new Size(54,32),AccessibleName=label,AccessibleDescription=enabled?"开启":"关闭",Cursor=Cursors.Hand};
            toggle.Click+=(s,e)=>{
                toggle.Selected=!toggle.Selected;
                toggle.AccessibleDescription=toggle.Selected?"开启":"关闭";
                toggle.Invalidate();
            };
            dialog.Controls.AddRange(new Control[]{title,toggle});
            return toggle;
        }
    }
}
