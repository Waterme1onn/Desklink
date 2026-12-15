using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        Button updateButton;
        ReleaseInfo availableUpdate, downloadedRelease;
        Version publishedVersion;
        string stagedUpdate, offeredVersion;

        async Task CheckAtStartup()
        {
            try {
                var release=await Updates.PublishedRelease();
                if(IsDisposed || Disposing)return;
                RememberUpdate(release);
                OfferAvailableUpdate();
            } catch(Exception e){Debug.WriteLine(e.Message);}
        }
        void RememberUpdate(ReleaseInfo release)
        {
            var previous=publishedVersion;
            publishedVersion=release==null?null:new Version(release.version);
            availableUpdate=publishedVersion!=null && publishedVersion>Updates.Current?release:null;
            updateButton.Text=availableUpdate==null?"检查更新":"更新至 "+availableUpdate.version;
            if(previous!=publishedVersion && deviceRows.Length>0)ShowDevices(deviceRows);
        }
        async void OfferAvailableUpdate()
        {
            if(IsDisposed || !Visible || WindowState==FormWindowState.Minimized ||
                busy || receivingUpdate || HasSession || availableUpdate==null || offeredVersion==availableUpdate.version)return;
            await Busy(()=>ShowUpdateDialog(false));
        }
        Task CheckForUpdate(){return ShowUpdateDialog(true);}

        Task ShowUpdateDialog(bool check)
        {
            var release=downloadedRelease??availableUpdate;
            bool install=false, downloading=false;
            using(var cancellation=new CancellationTokenSource())
            using(var dialog=new DeskDialog("软件更新","当前版本  ·  "+Updates.Current,492,null,width:606)) {
                var message=DeskDialog.Copy("",31,368,543,23,9,false);
                var track=new Panel {Left=31,Top=395,Width=543,Height=6,BackColor=Theme.BlueTint,Visible=false};
                var fill=new Panel {Width=0,Height=6,BackColor=Theme.Accent};
                track.Controls.Add(fill);
                var action=DeskDialog.Action("下载并更新",true);
                action.Width=132;
                var close=DeskDialog.Action("关闭",false);
                close.Size=new Size(96,39);
                close.DialogResult=DialogResult.Cancel;
                dialog.CancelButton=close;
                dialog.Controls.AddRange(new Control[]{message,track,close});
                dialog.Actions(action,false);
                dialog.AcceptButton=null;
                GuideView changes=null;
                Action refresh=()=>{
                    if(changes!=null)changes.Dispose();
                    changes=new GuideView(UpdateNotes(release),false,true){Location=new Point(30,104),Size=new Size(546,253)};
                    dialog.Controls.Add(changes);
                    action.Visible=release!=null;
                    close.Top=action.Top;
                    close.Left=(release==null?action.Right:action.Left-10)-close.Width;
                    action.Text=stagedUpdate!=null?"安装并重启":"下载并更新";
                    if(release!=null)offeredVersion=release.version;
                };
                refresh();
                dialog.ActiveControl=changes;
                dialog.FormClosing+=(s,e)=>{if(downloading)cancellation.Cancel();};
                dialog.Shown+=async(s,e)=>{
                    if(!check)return;
                    message.Text="正在检查更新…";
                    action.Enabled=false;
                    try {
                        var latest=await Updates.PublishedRelease();
                        if(dialog.IsDisposed || !dialog.Visible || IsDisposed)return;
                        RememberUpdate(latest);
                        release=downloadedRelease??availableUpdate;
                        refresh();
                        message.Text=stagedUpdate!=null?"已下载，可结束会话后安装。":
                            availableUpdate==null?"当前已是最新版本。":"发现新版本，可下载并更新。";
                    } catch(Exception ex) {
                        if(!dialog.IsDisposed)message.Text="检查失败："+ex.GetBaseException().Message;
                    } finally {if(!dialog.IsDisposed)action.Enabled=true;}
                };
                action.Click+=async(s,e)=>{
                    if(release==null || downloading || IsDisposed)return;
                    startupOffer=null;
                    if(stagedUpdate==null) {
                        downloading=true;
                        action.Enabled=false;close.Text="取消下载";
                        track.Visible=true;fill.Width=0;
                        message.Text="正在下载 0%…";
                        var progress=new Progress<long>(bytes=>{
                            if(dialog.IsDisposed || !downloading)return;
                            int percent=(int)(bytes*100/release.bytes);
                            fill.Width=track.Width*percent/100;
                            message.Text=percent>=100?"正在校验更新包…":
                                String.Format("正在下载 {0}%  ·  {1:0.0} / {2:0.0} MB",percent,bytes/1048576d,release.bytes/1048576d);
                        });
                        try {
                            stagedUpdate=await Updates.Download(release,progress,cancellation.Token);
                            downloadedRelease=release;
                        } catch(OperationCanceledException) {
                            return;
                        } catch(Exception ex) {
                            if(!dialog.IsDisposed){message.Text="下载失败："+ex.GetBaseException().Message;track.Visible=false;}
                            return;
                        } finally {
                            downloading=false;
                            if(!dialog.IsDisposed){action.Enabled=true;close.Text="关闭";}
                        }
                    }
                    if(IsDisposed || dialog.IsDisposed || !dialog.Visible)return;
                    if(HasSession){
                        action.Text="安装并重启";message.Text="更新已下载。结束会话后可安装。";
                        return;
                    }
                    install=true;
                    dialog.DialogResult=DialogResult.OK;
                };
                if(!check)startupOffer=dialog;
                try {dialog.ShowDialog(this);}
                finally {startupOffer=null;}
            }
            if(install && !IsDisposed)InstallUpdate();
            return Task.FromResult(0);
        }
        internal static string UpdateNotes(ReleaseInfo release)
        {
            string current="v"+Updates.Current+" · 当前版本\n"+Updates.Notes("DoveDesk.ReleaseNotes");
            string history=Updates.Notes("DoveDesk.ReleaseHistory");
            if(!String.IsNullOrWhiteSpace(history))current+="\n\n"+history;
            if(release==null)return current;
            string notes=String.IsNullOrWhiteSpace(release.notes)?"此版本没有附带更新说明。":release.notes;
            return "v"+release.version+" · 新版本\n"+notes+"\n\n"+current;
        }
        void InstallUpdate()
        {
            if(HasSession){status.Text="更新已下载。结束会话后可安装。";return;}
            Updates.Begin(stagedUpdate);
            StopPeer();
            ExitNow();
        }
    }
}
