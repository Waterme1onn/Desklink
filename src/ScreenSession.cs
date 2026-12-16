using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        TaskCompletionSource<Size> displayReply;
        Timer displayPulse;
        DateTime lastDisplayAck;
        bool displayConfirmed,displayRequested,displayRevoked,displayEngaged;
        int displayRound;
        const int RestoreShortcut=7317;

        void SendDisplay(string value){
            if(assisting || ending || !peerReady || peerSession==null || peer==null)return;
            try{peer.PairMessage("exchange",peerSession,"display|"+value);}
            catch(System.IO.IOException){}
        }
        async Task<Profile> PrepareDisplay(Profile profile,bool tunnel){
            if(!profile.Hidden)return profile.WireProfile();
            if(!tunnel || assisting || peerVersion==null || peerVersion<new Version(0,3,7))
                throw new InvalidOperationException("关闭实体屏显示需要双方使用 0.3.7 以上的同账号设备连接。");
            if(profile.Covered && peerVersion<new Version(0,3,9))
                throw new InvalidOperationException("原桌面遮罩需要对方升级至 0.3.9 或以上版本。");
            var reply=new TaskCompletionSource<Size>(TaskCreationOptions.RunContinuationsAsynchronously);
            displayReply=reply;
            try{
                SendDisplay(profile.Covered?"cover":"prepare");
                if(await Task.WhenAny(reply.Task,Task.Delay(5000))!=reply.Task || reply.Task.Result.IsEmpty)
                    throw new InvalidOperationException(profile.Covered?"原桌面遮罩不可用，请检查对方是否为 Windows 10 2004 或以上版本及恢复快捷键是否被占用。":"对方未能备份显示配置，已取消切换。请检查对方的接入服务。");
                return profile.WireProfile();
            }finally{if(displayReply==reply)displayReply=null;}
        }
        void BeginDisplayPulse(){
            if(playback==null || !playback.Profile.Hidden || !playback.Tunnel || assisting)return;
            bool cover=playback.Profile.Covered;
            string hold=cover?"keep-cover":"hold";
            displayConfirmed=false;
            sessionWindow.ScreenStatus(playback.Wire.Resolution," · 切换中");
            lastDisplayAck=DateTime.UtcNow;
            displayPulse=new Timer{Interval=1500};
            displayPulse.Tick+=async(s,e)=>{
                if(displayPulse!=s)return;
                if((DateTime.UtcNow-lastDisplayAck).TotalSeconds>6){
                    displayPulse.Stop();
                    await DisconnectSession();
                    if(!IsDisposed && !HasSession)status.Text=cover?"无法确认原桌面遮罩，已断开。可改用独占虚拟屏。":"无法确认虚拟屏独占，已断开。请检查被控电脑的虚拟显示器驱动。";
                    return;
                }
                SendDisplay(hold);
            };
            displayPulse.Start();SendDisplay(hold);
        }
        void EndDisplayPulse(){
            if(displayReply!=null)displayReply.TrySetResult(Size.Empty);
            if(displayPulse!=null){
                displayPulse.Dispose();displayPulse=null;
                SendDisplay("restore");
            }
            displayConfirmed=false;
        }
        void ReleaseDisplay(){
            displayRound++;
            if(displayRequested){
                displayRequested=false;displayEngaged=false;
                var lease=noticeRequested?null:HostLifetime.Display;
                ClearNotices();
                if(lease!=null)try{lease.Release();}catch(ObjectDisposedException){}
                if(IsHandleCreated)UnregisterHotKey(Handle,RestoreShortcut);
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        async Task DisplayCommand(string command){
            if(!hostBusy){
                if(displayPulse!=null && playback!=null && command==(playback.Profile.Covered?"covered":"active")){
                    lastDisplayAck=DateTime.UtcNow;
                    if(!displayConfirmed && sessionWindow!=null){
                        displayConfirmed=true;sessionWindow.ScreenStatus(playback.Wire.Resolution,playback.Profile.Covered?" · 遮罩":" · 独占");RefreshSession();
                    }
                }
                if(displayReply!=null && command.StartsWith("size|",StringComparison.Ordinal)){
                    string[] fields=command.Split('|');
                    int w,h;
                    if(fields.Length==3 && int.TryParse(fields[1],out w) && int.TryParse(fields[2],out h)
                        && w>=320 && h>=240 && w<=16384 && h<=16384)
                        displayReply.TrySetResult(new Size(w,h));
                    else displayReply.TrySetResult(Size.Empty);
                }
                return;
            }
            if(command=="restore"){ReleaseDisplay();return;}
            if(command=="cover"){PrepareNotices();return;}
            if(command=="keep-cover"){HoldNotices();return;}
            if(noticeRequested && command=="hold")return;
            var lease=HostLifetime.Display;
            if(displayRevoked || lease==null || !HostLifetime.Managed){
                if(command=="prepare")SendDisplay("size|0|0");
                return;
            }
            if(command=="prepare"){
                if(displayRequested)ReleaseDisplay();
                int round=++displayRound;
                displayRequested=true;
                for(int i=0;i<20 && (lease.Active || lease.Armed);i++){
                    await Task.Delay(100);
                    if(round!=displayRound || ending || IsDisposed)return;
                }
                if(lease.Active || lease.Armed)return;
                var size=Screen.PrimaryScreen.Bounds.Size;
                lease.Prepare();
                for(int i=0;i<20 && !lease.Armed;i++){
                    await Task.Delay(100);
                    if(round!=displayRound || ending || IsDisposed)return;
                }
                if(!lease.Armed || !RegisterHotKey(Handle,RestoreShortcut,0x4007,(uint)Keys.F9)){
                    ReleaseDisplay();SendDisplay("size|0|0");return;
                }
                SendDisplay("size|"+size.Width+"|"+size.Height);
            }else if(command=="hold" && displayRequested && peerVideo && lease.Armed){
                lease.Pulse();
                if(lease.Active){
                    if(!displayEngaged){displayEngaged=true;RefreshSession();}
                    SendDisplay("active");
                }
            }
        }
    }
}
