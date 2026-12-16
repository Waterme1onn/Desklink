using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        ApolloPairing hostAdmin;
        ApolloPairing.ClientInfo[] hostClients=new ApolloPairing.ClientInfo[0];
        System.Windows.Forms.Timer hostMonitor;
        bool pollingHost, hostStateUnknown;
        DateTime nextHostPoll;

        void StartHostMonitor()
        {
            hostMonitor=new System.Windows.Forms.Timer {Interval=2000};
            hostMonitor.Tick+=async(s,e)=>await PollHost();
            hostMonitor.Start();
        }
        async Task PollHost()
        {
            if(pollingHost || hostPairing!=null || ending || IsDisposed || DateTime.UtcNow<nextHostPoll)return;
            if(hostAdmin==null && LocalSecrets.Get("apollo")==null && LocalSecrets.Get("apollo-existing")==null)return;
            pollingHost=true;
            try {
                if(!Availability.Running()) {hostClients=new ApolloPairing.ClientInfo[0];hostStateUnknown=false;return;}
                if(hostAdmin==null)hostAdmin=await ApolloPairing.Open(CancellationToken.None);
                if(IsDisposed)return;
                if(hostAdmin==null)hostStateUnknown=true;
                if(hostAdmin!=null) {
                    var clients=await hostAdmin.Connected(CancellationToken.None);
                    if(IsDisposed || ending)return;
                    bool wasConnected=hostClients.Length>0;
                    hostClients=clients;
                    hostStateUnknown=false;
                    if(!wasConnected && clients.Length>0 && !Visible && tray!=null)
                        tray.ShowBalloonTip(3000,"此电脑正被控制","在 Desklink 托盘菜单中可结束被控。",ToolTipIcon.Info);
                }
            } catch(Exception) {
                if(hostAdmin!=null){hostAdmin.Dispose();hostAdmin=null;}
                hostStateUnknown=true;
                nextHostPoll=DateTime.UtcNow.AddSeconds(hostClients.Length>0?2:15);
            } finally {
                pollingHost=false;
                if(!IsDisposed)RefreshSession();
            }
        }
        async Task DisconnectSession()
        {
            if(ending)return;
            if(assisting){await EndAssist("临时协助已结束，连接码已失效。");return;}
            if(!HasSession)return;
            bool inbound=hostBusy || hostClients.Length>0;
            bool usePeer=(pending && sessionWindow==null) || peerSession!=null;
            bool hadClient=sessionWindow!=null;
            var activeHosts=hostClients;
            ending=true;streamAttempt++;ReleaseDisplay();
            if(pairCompletion!=null)pairCompletion.TrySetResult(false);
            if(hostPairing!=null){hostPairing.Cancel();hostPairing=null;}
            RefreshSession();
            if(hadClient)CloseClient();
            if(usePeer && peer!=null) {
                try {
                    if(!signalUp) throw new IOException();
                    peer.Disconnect();
                    var closingPeer=peer;
                    await Task.Delay(1500);
                    if(IsDisposed || !ending || peer!=closingPeer)return;
                } catch(IOException) {}
                StopPeer();
                status.Text="远程连接已结束。异地接入正在恢复。";
                if(user!=null && !IsDisposed)await Busy(()=>StartPeer(AutoReceive()));
                return;
            }
            try {
                if(inbound && activeHosts.Length>0) {
                    if(hostAdmin==null)hostAdmin=await ApolloPairing.Open(CancellationToken.None);
                    if(hostAdmin==null)throw new InvalidOperationException("请先在「此电脑」绑定本机接入组件。");
                    foreach(var host in activeHosts)
                        await hostAdmin.Disconnect(host.uuid,CancellationToken.None);
                    hostClients=await hostAdmin.Connected(CancellationToken.None);
                }
                status.Text="远程连接已结束。";
            } catch(Exception e){status.Text=e.GetBaseException().Message;}
            finally {
                if(!IsDisposed){ClearPeerSession(null);nextHostPoll=DateTime.MinValue;}
            }
        }
        Task ExistingHost()
        {
            if(HasSession)throw new InvalidOperationException("请先结束当前会话。");
            using(var dialog=DeskDialogs.Login(async(name,password)=>{
                using(var admin=await ApolloPairing.Existing(name,password,CancellationToken.None)){}
                LocalSecrets.Save("apollo-existing",name+"\n"+password);
                if(hostAdmin!=null){hostAdmin.Dispose();hostAdmin=null;}
                nextHostPoll=DateTime.MinValue;
            },true))
                if(dialog.ShowDialog(this)==DialogResult.OK)status.Text="本机接入组件已绑定。";
            return Task.FromResult(0);
        }
        async Task EnterPin()
        {
            if(assisting)throw new InvalidOperationException("临时协助期间不能手动配对。");
            using(var dialog=new DeskDialog("局域网首次配对","输入控制电脑在 Desklink 里显示的四位配对码。",310,"\uE72E")) {
                var input=new InputWell("四位配对码",165,4);
                var submit=DeskDialog.Action("确认配对",true);
                submit.DialogResult=DialogResult.OK;
                dialog.Controls.Add(input);dialog.Actions(submit);
                dialog.ActiveControl=input.Input;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(!Regex.IsMatch(input.Input.Text,@"^[0-9]{4}$"))throw new ArgumentException("请输入四位数字配对码。");
                if(hostPairing!=null)throw new InvalidOperationException("已有配对正在进行。");
                using(var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(23))) {
                    hostPairing=lifetime;
                    try {
                        using(var admin=await ApolloPairing.Open(lifetime.Token)) {
                            if(admin==null)throw new InvalidOperationException("已有接入配置，请先绑定本机管理账号。");
                            await admin.Complete(input.Input.Text,Guid.NewGuid().ToString("N"),lifetime.Token);
                        }
                    } finally {
                        if(hostPairing==lifetime)hostPairing=null;
                    }
                }
                nextHostPoll=DateTime.MinValue;
                status.Text="已完成配对。";
            }
        }
    }
}
