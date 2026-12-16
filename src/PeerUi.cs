using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        DirectPeer peer;
        Device[] deviceRows = new Device[0];
        readonly HashSet<string> online = new HashSet<string>();
        readonly HashSet<string> signedIn = new HashSet<string>();
        bool signalUp, receive, pending, hostBusy;
        string signalNotice;
        int peerGeneration;

        void StopPeer()
        {
            if(hostPairing!=null){hostPairing.Cancel();hostPairing=null;}
            if(pairCompletion!=null)pairCompletion.TrySetResult(false);
            peerGeneration++;
            var old = peer; peer = null;
            if (old != null) old.Dispose();
            online.Clear(); signedIn.Clear(); signalUp = false; receive = false;
            ClearPeerSession(null);
            RefreshAccessSurface();
        }
        async Task StartPeer(bool mayReceive)
        {
            if (user == null) throw new InvalidOperationException("请先登录 dove.best。");
            if (HasSession) throw new InvalidOperationException("请先结束当前连接。");
            string id = LocalId();
            if (!deviceRows.Any(d => d.id == id)) throw new InvalidOperationException("先在「此电脑」绑定这台设备。");
            if (mayReceive && !Availability.Running()) throw new InvalidOperationException("请先开启本机接入服务。");
            if (mayReceive && !DirectPeer.Elevated()) throw new InvalidOperationException("请以管理员身份打开客户端，以启用直连网卡。");
            var expected=user;
            int previous=peerGeneration;
            var session = await accounts.Session();
            if(IsDisposed || user!=expected || previous!=peerGeneration || HasSession)return;
            if (session == null || session.uid != user.uid) { await ResetAccount(); throw new InvalidOperationException("账号会话已失效。"); }
            StopPeer();
            int generation = peerGeneration;
            peer = new DirectPeer(id, accounts.SessionCookie(), mayReceive, evt => {
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke(new Action(async () => { if (generation == peerGeneration) await OnPeerEvent(evt); })); }
                catch (InvalidOperationException) {}
            });
            receive = mayReceive;
            RefreshAccessSurface();
        }
        async Task OnPeerEvent(PeerEvent evt)
        {
            int generation=peerGeneration;
            if(assisting && await AssistEvent(evt))return;
            if(generation!=peerGeneration)return;
            switch (evt.kind)
            {
                case "check-update":await ReceiveDeviceUpdate(evt.from);return;
                case "update-status":UpdateFeedback(evt);return;
                case "online":
                    signalUp = true;
                    if(signalNotice!=null && status.Text==signalNotice)status.Text="";
                    signalNotice=null;
                    RefreshAccessSurface();
                    break;
                case "presence":
                    deviceVersions=evt.versions??new Dictionary<string,string>();
                    Version before,after;
                    if(updateTarget!=null && Version.TryParse(previousVersion,out before) &&
                        Version.TryParse(DeviceVersion(updateTarget),out after) && after>before) {
                        updateTarget=null;
                        status.Text="对方已更新至 v"+after+"，并重新上线。";
                    }
                    online.Clear(); foreach (string id in evt.devices ?? new string[0]) online.Add(id);
                    signedIn.Clear(); foreach (string id in evt.signedIn ?? new string[0]) signedIn.Add(id);
                    if(updateTarget!=null && !signedIn.Contains(updateTarget))updateState="待上线";
                    try
                    {
                        if (user != null && signedIn.Any(id=>!deviceRows.Any(d=>d.id==id)))
                        {
                            var current=user;
                            var catalog=await accounts.Devices();
                            if (user!=current) break;
                            UpdateDeviceCatalog(catalog);
                        }
                        else ShowDevices(deviceRows);
                    }
                    catch (Exception) { status.Text="设备状态已更新，目录暂时无法同步。"; }
                    break;
                case "superseded":
                    if(hostBusy && !peerReady && peerSession==evt.session)ClearPeerSession(null);
                    break;
                case "incoming":
                    if(HasSession && !(assisting && assistHosting && assistAccepted && !hostBusy)) {peer.Disconnect();break;}
                    status.Text="";
                    var source=deviceRows.FirstOrDefault(device=>device.id==evt.from);
                    peerSession=evt.session;hostBusy=true;
                    Version.TryParse(evt.fromVersion,out peerVersion);
                    sessionName=assisting?"临时协助 · 访客":source==null?"同账号设备":source.name;
                    if(!assisting && !RemindPeerVersion(evt.fromVersion) && !Visible && tray!=null)
                        tray.ShowBalloonTip(3000,"收到远程连接","可从 Desklink 托盘菜单中结束被控。",System.Windows.Forms.ToolTipIcon.Info);
                    break;
                case "remote-version":
                    if(!ending && pending){
                        Version.TryParse(evt.fromVersion,out peerVersion);
                        if(!assisting)RemindPeerVersion(evt.fromVersion);
                    }
                    break;
                case "lock-after":
                    if(!assisting && hostBusy && peerReady && peerSession==evt.session && !ending)
                        lockWhenPeerLeaves=evt.detail=="on";
                    break;
                case "ready":
                    if(ending || (evt.detail=="answer"?!hostBusy:!pending))break;
                    peerSession=evt.session;peerReady=true;RefreshSession();
                    if(evt.detail=="answer")break;
                    int attempt=streamAttempt;
                    string startError=null;
                    try
                    {
                        string entries=await PairIfNeeded(evt);
                        if(generation!=peerGeneration || attempt!=streamAttempt || ending || !pending || IsDisposed)break;
                        await StartClient(sessionName,evt.address,entries);
                        if(attempt==streamAttempt)pending=false;
                    }
                    catch (Exception e) {
                        if(generation!=peerGeneration || attempt!=streamAttempt || IsDisposed)break;
                        startError=e.GetBaseException().Message;
                    }
                    if(startError!=null){
                        await DisconnectSession();
                        if(!IsDisposed)status.Text="启动远程桌面失败："+startError;
                    }
                    break;
                case "latency":
                    if(peerSession==evt.session)latency=evt.rttMs;
                    break;
                case "video-fps":
                    if(peerSession==evt.session){incomingFps=evt.fps;incomingKbps=evt.videoKbps;}
                    break;
                case "exchange":
                    if(!assisting && user!=null && !ending && peerReady && peerSession==evt.session && evt.detail!=null && evt.detail.StartsWith("display|",StringComparison.Ordinal)){
                        try{await DisplayCommand(evt.detail.Substring(8));}catch(ObjectDisposedException){}
                        return;
                    }
                    if(exchange!=null && !assisting && !ending && peerReady && peerSession==evt.session && evt.detail!=null && evt.detail.StartsWith("x|"))exchange.Pass(evt.detail);
                    return;
                case "hardware":
                    if(!assisting && !hostBusy && !ending && peerReady && peerSession==evt.session && deviceProfilePreference!=null &&
                        user!=null && HardwareInfo.Decode(evt.detail)!=null){
                        try{LocalSecrets.Save("hardware-"+deviceProfilePreference,DateTime.Now.ToString("yyyy-MM-dd HH:mm")+"|"+evt.detail);}
                        catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
                    }
                    break;
                case "wallpaper":
                    if(!assisting && !hostBusy && !ending && peerReady && peerSession==evt.session && deviceProfilePreference!=null &&
                        Wallpaper.Valid(evt.detail) && user!=null){
                        try{
                            LocalSecrets.Save("cover-"+deviceProfilePreference,evt.detail);
                            UpdateCover(deviceProfilePreference,evt.detail);
                        }catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
                    }
                    break;
                case "video":
                    if(hostBusy && peerSession==evt.session && !ending){
                        bool firstVideo=!peerVideo;
                        peerVideo=true;
                        if(!assisting && firstVideo && peerVersion!=null && peerVersion>=new Version(0,3,5))
                            ShareHardware(evt.session);
                        if(!assisting && firstVideo && peerVersion!=null && peerVersion>=new Version(0,3,4) && LocalSecrets.Get("share-cover")!="off")
                            ShareWallpaper(evt.session);
                        if(!Visible && tray!=null)tray.ShowBalloonTip(3000,"此电脑正被控制","在 Desklink 托盘菜单中可结束被控。",System.Windows.Forms.ToolTipIcon.Info);
                    }
                    break;
                case "pair-pin":if(hostBusy && peerSession==evt.session && !ending)await AnswerPair(evt);break;
                case "pair-result":
                    if(pairCompletion!=null && clientPairSession==evt.session)pairCompletion.TrySetResult(evt.detail=="ok");
                    break;
                case "closed": ClearPeerSession("远程连接已结束，可重新连接。"); break;
                case "offline": ClearPeerSession("对方未开启异地接入，或已离线。"); break;
                case "busy": ClearPeerSession("对方正在处理另一条连接，或未能建立直连。"); break;
                case "error":
                    ClearPeerSession(evt.detail == "peer disconnected"?"对方已断开，远程连接结束。":evt.detail == "no direct UDP path"
                    ? "两端已交换连接信息，但未找到可用的直连线路。"
                    : "直连异常：" + evt.detail); break;
                case "signal-error":
                case "exited":
                    if(evt.kind=="exited")StopPeer();
                    else if(!peerReady && (pending || hostBusy))ClearPeerSession(null);
                    signalUp = false; online.Clear(); signedIn.Clear(); ShowDevices(deviceRows);
                    signalNotice = evt.kind=="exited" ? "直连组件已停止，请刷新设备列表以恢复连接。"
                        : evt.detail == "HTTP 404" ? "线上异地信令接口尚未发布。"
                        : evt.detail == "HTTP 401" || evt.detail == "HTTP 403" ? "账号或设备授权已失效，请重新登录并检查绑定。"
                        : "异地在线服务暂时无法连接。";
                    status.Text=signalNotice;
                    RefreshAccessSurface();
                    break;
            }
            if(!IsDisposed)RefreshSession();
        }
        bool RemindPeerVersion(string reportedVersion)
        {
            string message=PeerVersionMessage(reportedVersion,sessionName);
            if(message==null)return false;
            status.Text=message;
            if(!Visible && tray!=null)tray.ShowBalloonTip(4200,"Desklink 版本提醒",message,System.Windows.Forms.ToolTipIcon.Info);
            return true;
        }
        internal static string PeerVersionMessage(string reportedVersion,string device)
        {
            if(reportedVersion==null)return null;
            device=device??"对方电脑";
            if(reportedVersion.Length==0)return "「"+device+"」使用旧版，可继续连接。建议稍后更新该设备。";
            Version remote;
            if(!Version.TryParse(reportedVersion,out remote) || remote==Updates.Current)return null;
            if(remote>Updates.Current)return "这台电脑版本较低，可继续连接。建议稍后更新本机。";
            return "「"+device+"」使用较低版本 v"+remote+"，可继续连接。建议稍后更新该设备。";
        }
        async Task ConnectDevice(Device device)
        {
            if (HasSession) throw new InvalidOperationException("请先结束当前连接。");
            if (!DirectPeer.Elevated()) throw new InvalidOperationException("请以管理员身份打开客户端，以启用直连网卡。");
            if (!signalUp)
            {
                if (peer == null) await StartPeer(AutoReceive());
                status.Text = "正在加载设备在线状态，稍后再点连接。";
                return;
            }
            if (!online.Contains(device.id)) throw new InvalidOperationException("请在对方电脑上开启「异地在线」。");
            status.Text="";
            peer.Connect(device.id); pending=true;sessionName=device.name;
            deviceProfilePreference="stream-profile-"+user.uid+"-"+device.id;
            RefreshSession();
        }
    }
}
