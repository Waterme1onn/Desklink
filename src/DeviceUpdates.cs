using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        Dictionary<string,string> deviceVersions=new Dictionary<string,string>();
        string updateTarget, previousVersion, updateState;
        DeskDialog startupOffer;
        bool receivingUpdate;

        internal static bool DeviceNeedsUpdate(string reported,Version published)
        {
            Version remote;
            return published!=null && Version.TryParse(reported,out remote) &&
                remote>=new Version(0,2,16) && remote<published;
        }

        string DeviceVersion(string id)
        {
            string version;
            return deviceVersions.TryGetValue(id,out version)?version:"";
        }
        void FinishDeviceUpdate(string message)
        {
            updateTarget=null;
            status.Text=message;
            ShowDevices(deviceRows);
        }
        async Task UpdateDevice(Device device)
        {
            if(updateTarget!=null || !online.Contains(device.id) ||
                !DeviceNeedsUpdate(DeviceVersion(device.id),publishedVersion))return;
            int request=++updateSequence;
            updateTarget=device.id;
            previousVersion=DeviceVersion(device.id);
            updateState="检查中";
            ShowDevices(deviceRows);
            var owner=user;
            try {await accounts.RequestUpdate(LocalId(),device.id);}
            catch(Exception error) {
                if(!IsDisposed && user==owner && updateTarget==device.id)
                    FinishDeviceUpdate(error.GetBaseException().Message);
                return;
            }
            if(IsDisposed || user!=owner || updateTarget!=device.id || request!=updateSequence)return;
            ExpireDeviceUpdate(request);
        }
        int updateSequence;
        async void ExpireDeviceUpdate(int request)
        {
            await Task.Delay(TimeSpan.FromMinutes(3));
            if(!IsDisposed && updateTarget!=null && request==updateSequence)
                FinishDeviceUpdate("暂未确认对方更新结果，请刷新设备列表查看版本。");
        }
        void UpdateFeedback(PeerEvent evt)
        {
            if(updateTarget==null || evt.from!=updateTarget)return;
            switch(evt.detail) {
                case "busy":FinishDeviceUpdate("对方正在使用 Desklink，请稍后再试。");return;
                case "current":FinishDeviceUpdate("对方已经是最新版本。");return;
                case "failed":FinishDeviceUpdate("对方未能完成更新，请稍后重试。");return;
                case "downloading":updateState="下载中";break;
                case "installing":updateState="重启中";break;
                default:return;
            }
            ShowDevices(deviceRows);
        }
        void ReplyUpdate(DirectPeer source,string sender,string detail)
        {
            if(source==null || source!=peer || IsDisposed)return;
            try {source.UpdateStatus(sender,detail);}
            catch(System.IO.IOException) {}
            catch(InvalidOperationException) {}
        }
        async Task ReceiveDeviceUpdate(string sender)
        {
            var source=peer;
            if(!receive || user==null || source==null || String.IsNullOrEmpty(sender))return;
            if(receivingUpdate || HasSession || (busy && startupOffer==null)) {
                ReplyUpdate(source,sender,"busy");return;
            }
            receivingUpdate=true;
            try {
                if(startupOffer!=null) {
                    startupOffer.Close();
                    await Task.Yield();
                }
                if(busy || HasSession || source!=peer){ReplyUpdate(source,sender,"busy");return;}
                busy=true;
                try {
                    var latest=await Updates.Check();
                    if(latest==null){ReplyUpdate(source,sender,"current");return;}
                    if(HasSession || source!=peer){ReplyUpdate(source,sender,"busy");return;}
                    ReplyUpdate(source,sender,"downloading");
                    status.Text="同账号设备请求更新，正在下载 v"+latest.version+"…";
                    if(downloadedRelease==null || downloadedRelease.sha256!=latest.sha256 || stagedUpdate==null) {
                        using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90)))
                            stagedUpdate=await Updates.Download(latest,null,timeout.Token);
                        downloadedRelease=latest;
                    }
                    if(IsDisposed || source!=peer)return;
                    await PollHost();
                    if(IsDisposed || source!=peer)return;
                    if(HasSession || pollingHost || hostStateUnknown || hostPairing!=null) {
                        status.Text="更新已下载，当前会话结束后可安装。";
                        ReplyUpdate(source,sender,"busy");return;
                    }
                    ReplyUpdate(source,sender,"installing");
                    await Task.Delay(250);
                    if(IsDisposed || source!=peer)return;
                    if(HasSession || hostPairing!=null){ReplyUpdate(source,sender,"busy");return;}
                    InstallUpdate();
                } finally {busy=false;}
            } catch(Exception error) {
                if(!IsDisposed)status.Text="更新失败："+error.GetBaseException().Message;
                ReplyUpdate(source,sender,"failed");
            } finally {receivingUpdate=false;}
        }
    }
}
