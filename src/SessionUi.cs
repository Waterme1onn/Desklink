using System;
using System.Drawing;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        readonly Label sessionTitle=new Label(), sessionDetail=new Label();
        readonly Label sessionDot=new Label {Text="●",Size=new Size(21,20),TextAlign=ContentAlignment.MiddleLeft,
            ForeColor=Theme.Accent,BackColor=Color.White};
        readonly DeskButton sessionStop=new DeskButton {Primary=true,Size=new Size(106,34)};
        readonly DeskButton showOverlay=new DeskButton {Text="显示悬浮条",Size=new Size(104,34)};
        DeskCard sessionCard;
        Label pageNotice;
        readonly Timer noticeTimer=new Timer {Interval=4000};
        Panel floatingSlot;
        int currentPage;
        ToolStripItem trayStop;
        string sessionName, peerSession;
        string deviceProfilePreference;
        int latency, streamAttempt;
        int? incomingFps,incomingKbps;
        bool peerReady, peerVideo, ending;

        bool HasSession {get{return assisting || pending || hostBusy || ending || sessionWindow!=null || hostClients.Length>0;}}
        string SessionTitle {
            get {
                if(ending)return "正在断开…";
                if(assisting && !hostBusy && sessionWindow==null)return assistHosting?(setupLifetime==null?"等待临时协助":"正在准备远程画面"):"正在请求临时协助";
                if(displayRequested && displayEngaged)return (noticeRequested?"原桌面遮罩":"虚拟屏独占")+" · 按 Ctrl + Alt + Shift + F9 恢复";
                if(peerVideo || hostClients.Length>0)return hostStateUnknown && !hostBusy?"正在确认被控状态":"此电脑正被控制";
                if(hostBusy)return peerReady?"直连已建立，等待画面":"有设备正在连接此电脑";
                if(sessionWindow!=null && sessionWindow.Streaming)return displayPulse==null?"正在控制远程电脑":displayConfirmed?(playback.Profile.Covered?"正在控制 · 原桌面遮罩":"正在控制 · 虚拟屏独占"):"正在确认被控屏幕状态";
                if(sessionWindow!=null && playback!=null && playback.Profile.Virtual)return "正在启动虚拟屏";
                if(peerReady && pending && sessionWindow==null)return "直连已建立，正在确认桌面入口";
                if(pending || sessionWindow!=null)return peerReady?"直连已建立，正在打开桌面":"正在连接远程电脑";
                if(hostStateUnknown)return "暂时无法读取本机接入状态";
                if(restoringView && user==null)return "正在恢复登录…";
                if(receive)return signalUp?"在线，可接受连接":"正在连接在线服务…";
                return user==null?"当前无远程会话":"自动接入已关闭";
            }
        }
        string SessionDetail {
            get {
                if(HasSession) {
                    string device=sessionName??(hostClients.Length>0?hostClients[0].name:"同账号设备");
                    string route=peerReady?(latency>0?"P2P 直连 · 往返 "+latency+" ms":"P2P 直连"):
                        sessionWindow!=null && !pending?"地址直连":"";
                    return String.IsNullOrWhiteSpace(route)?device:device+"   ·   "+route;
                }
                return "";
            }
        }
        Control BuildFooter()
        {
            var foot=new Panel {Width=664,Margin=Padding.Empty,BackColor=Theme.Canvas};
            floatingSlot=foot;
            var session=new DeskCard {Left=0,Top=0,Height=68,SoftShadow=true};
            sessionCard=session;
            sessionTitle.Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold);
            sessionTitle.ForeColor=Theme.Ink;
            sessionDetail.ForeColor=Theme.Quiet;
            sessionStop.Click+=async(s,e)=>await DisconnectSession();
            showOverlay.Click+=(s,e)=>{if(promptAvailable)ViewStartupPrompt();else if(sessionWindow!=null)sessionWindow.SetOverlayEnabled(true);};
            foreach(var caption in new[]{sessionTitle,sessionDetail}) {
                caption.AutoEllipsis=true;caption.BackColor=Color.White;caption.Height=21;
            }
            status.AutoSize=false;status.AutoEllipsis=true;status.MaximumSize=Size.Empty;
            status.Font=new Font("Microsoft YaHei UI",9);
            status.AccessibleName="最新通知";
            status.ForeColor=Theme.Quiet;
            status.TextAlign=ContentAlignment.MiddleLeft;
            noticeTimer.Tick+=(s,e)=>{noticeTimer.Stop();status.Text="";};
            status.Disposed+=(s,e)=>noticeTimer.Dispose();
            status.TextChanged+=(s,e)=>{
                noticeTimer.Stop();
                if(!String.IsNullOrWhiteSpace(status.Text))noticeTimer.Start();
                pageNotice.Text=status.Text;
                UpdateFooter();
            };
            session.Controls.AddRange(new Control[]{sessionDot,sessionTitle,sessionDetail,showOverlay,sessionStop});
            foot.Controls.AddRange(new Control[]{session,status});
            foot.Resize+=(s,e)=>{
                session.Width=Math.Max(0,foot.Width);
                LayoutSessionCard();
                status.Width=Math.Max(0,session.Width-58);
            };
            UpdateFooter();
            return foot;
        }
        void UpdateFooter()
        {
            bool home=currentPage==0;
            status.Visible=false;
            floatingSlot.Visible=home;
            LayoutSessionCard();
            LayoutFloatingCard();
        }
        void LayoutFloatingCard()
        {
            if(floatingSlot==null || bodyScroll.Width<90)return;
            int w=Math.Min(675,bodyScroll.Width-56),h=sessionCard.Height;
            var bounds=new Rectangle(28,Math.Max(0,bodyScroll.Height-h-11),w,h);
            if(floatingSlot.Bounds!=bounds || floatingSlot.Region==null){
                floatingSlot.Bounds=bounds;
                // Clip the HWND itself so uncovered pixels and clicks belong to the list.
                using(var path=Theme.Rounded(new Rectangle(5,5,w-11,h-11),18))
                    floatingSlot.Region=new Region(path);
            }
            var pad=body.Padding;
            int tail=currentPage==0?h+18:12;
            if(pad.Bottom!=tail)body.Padding=new Padding(pad.Left,pad.Top,pad.Right,tail);
        }
        void LayoutSessionCard()
        {
            bool active=HasSession;
            sessionCard.Height=active?68:49;
            bool reopen=promptAvailable || (sessionWindow!=null && sessionWindow.Streaming && !sessionWindow.OverlayEnabled);
            showOverlay.Text=promptAvailable?"查看提示":"显示悬浮条";
            showOverlay.Visible=reopen;
            int textWidth=Math.Max(0,sessionCard.Width-(active?(reopen?282:170):57));
            sessionDot.Location=new Point(16,active?11:14);
            sessionTitle.SetBounds(39,active?9:13,textWidth,23);
            sessionTitle.TextAlign=ContentAlignment.MiddleLeft;
            sessionDetail.SetBounds(39,32,textWidth,20);
            sessionDetail.Visible=active;
            sessionStop.Location=new Point(sessionCard.Width-122,16);
            showOverlay.Location=new Point(sessionStop.Left-112,16);
        }
        void RefreshSession()
        {
            BeginExchange();
            sessionTitle.Text=SessionTitle;sessionDetail.Text=SessionDetail;
            sessionStop.Visible=HasSession;sessionStop.Enabled=!ending;
            sessionStop.Text=hostBusy || hostClients.Length>0?"结束被控":pending && sessionWindow==null?"取消连接":"断开控制";
            if(assisting && !hostBusy && sessionWindow==null)sessionStop.Text="取消协助";
            UpdateFooter();
            if(sessionWindow!=null)sessionWindow.UpdateMetrics(latency,incomingFps,incomingKbps);
            RefreshTray();
        }
        void ClearPeerSession(string notice)
        {
            ReleaseDisplay();displayRevoked=false;EndDisplayPulse();EndExchange();
            bool outgoing=peerSession!=null && !hostBusy;
            bool shouldLock=hostBusy && peerVideo && lockWhenPeerLeaves;
            if(hostPairing!=null){hostPairing.Cancel();hostPairing=null;}
            if(pairCompletion!=null)pairCompletion.TrySetResult(false);
            pending=false;hostBusy=false;peerReady=false;peerVideo=false;ending=false;peerSession=null;latency=0;
            lockWhenPeerLeaves=false;peerVersion=null;
            deviceProfilePreference=null;
            incomingFps=null;
            incomingKbps=null;
            if(outgoing){streamAttempt++;CloseClient();}
            if(sessionWindow==null){sessionName=null;playback=null;}
            if(notice!=null)status.Text=notice;
            RefreshSession();
            if(shouldLock && !LockWorkStation() && !IsDisposed)status.Text="远程会话已结束，Windows 未能锁屏。";
        }
    }
}
