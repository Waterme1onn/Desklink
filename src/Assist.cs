using System;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        bool assisting,assistHosting,assistAccepted,assistStopping,temporaryService,assistPaired;
        string assistID,assistCode,assistOther,assistTarget;
        readonly Timer assistTimer=new Timer {Interval=300000};
        readonly InputWell remoteId=new InputWell("对方设备 ID",79,24);
        readonly InputWell remoteCode=new InputWell("临时连接码",79,12,true);
        Label ownNumber,oneTime,assistStatus;
        Button generate,join,history;
        DeskDialog confirmAssist;
        static byte[] Digest(string input)
        {
            using(var hash=SHA256.Create())return hash.ComputeHash(Encoding.ASCII.GetBytes(input));
        }
        static string Hex(byte[] data){return BitConverter.ToString(data).Replace("-","").ToLowerInvariant();}
        internal static string AssistNumber(string secret)
        {
            long n=0;
            foreach(byte b in Digest(secret).Take(6))n=n*256+b;
            return (n%1000000000000L).ToString("D12",System.Globalization.CultureInfo.InvariantCulture);
        }
        static string OwnerKey()
        {
            string key=LocalSecrets.Get("assist-owner");
            if(Regex.IsMatch(key??"","^[a-f0-9]{64}$"))return key;
            byte[] bytes=new byte[32];
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            key=Hex(bytes);
            LocalSecrets.Save("assist-owner",key);
            return key;
        }
        static string FormatNumber(string id){return id.Substring(0,4)+" "+id.Substring(4,4)+" "+id.Substring(8);}
        internal static string[] RecentIds(string saved,string add=null)
        {
            return new[]{add}.Concat((saved??"").Split(',')).Where(id=>Regex.IsMatch(id??"",@"\A[0-9]{12}\z")).Distinct().Take(8).ToArray();
        }
        void RememberAssist()
        {
            if(!assisting || assistHosting || assistOther==null)return;
            try{
                LocalSecrets.Save("assist-history",String.Join(",",RecentIds(LocalSecrets.Get("assist-history"),assistOther)));
                remoteId.Input.Text=FormatNumber(assistOther);
                assistOther=null;
            }catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
        }
        Task PickRecent()
        {
            var ids=RecentIds(LocalSecrets.Get("assist-history"));
            if(ids.Length==0){status.Text="成功连接后，这里会记住对方的设备 ID。";return Task.FromResult(0);}
            var menu=new ContextMenuStrip {ShowImageMargin=false,Font=Font};
            foreach(string id in ids)menu.Items.Add(FormatNumber(id),null,(s,e)=>{
                remoteId.Input.Text=FormatNumber(id);remoteCode.Input.Clear();remoteCode.Input.Focus();
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("清空记录",null,async(s,e)=>await Busy(()=>{
                LocalSecrets.Clear("assist-history");remoteId.Input.Clear();return Task.FromResult(0);
            }));
            menu.Closed+=(s,e)=>menu.Dispose();
            menu.Show(history,new Point(0,history.Height));
            return Task.FromResult(0);
        }
        void BuildAssist()
        {
            var help=new DeskCard{Width=667,Height=218,Margin=new Padding(0,0,0,14)};
            help.Controls.Add(DeskDialog.Copy("邀请他人控制此电脑",21,18,410,27,13,true));
            help.Controls.Add(DeskDialog.Copy("只把 ID 和临时码告诉可信的人。对方申请后，还需你在本机确认。",21,48,619,23,9,false));
            help.Controls.Add(DeskDialog.Copy("本机设备 ID",21,86,180,20,9,false));
            help.Controls.Add(DeskDialog.Copy("临时连接码",327,86,173,20,9,false));
            ownNumber=DeskDialog.Copy("—",19,109,224,36,16,true);
            oneTime=DeskDialog.Copy("未生成",325,109,175,36,15,true);
            oneTime.ForeColor=Theme.AccentDark;
            assistStatus=DeskDialog.Copy("ID 固定，临时码 5 分钟内有效，仅限一次。",21,166,620,37,9,false);
            var copy=Button("复制",()=>{Clipboard.SetText(assistID);status.Text="已复制本机 ID。";return Task.FromResult(0);});
            copy.SetBounds(235,107,65,34);
            generate=Button("生成临时码",()=>assisting?EndAssist("已结束临时协助。"):BeginAssist(true));
            generate.SetBounds(510,104,132,40);
            help.Controls.AddRange(new Control[]{ownNumber,copy,oneTime,generate,assistStatus});
            direct.Controls.Add(help);
            var request=new DeskCard {Width=667,Height=174,Margin=new Padding(0,0,0,14)};
            request.Controls.Add(DeskDialog.Copy("控制另一台电脑",21,18,410,27,13,true));
            request.Controls.Add(DeskDialog.Copy("无需登录。最近连接只记录设备 ID，不保存临时码。",21,48,600,21,9,false));
            history=Button("最近连接 ▾",PickRecent);history.SetBounds(526,16,116,35);
            remoteId.SetBounds(21,81,285,65);remoteCode.SetBounds(318,81,181,65);
            join=Button("发起连接",()=>BeginAssist(false));((DeskButton)join).Primary=true;
            join.SetBounds(510,103,132,43);
            remoteCode.Input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;join.PerformClick();}};
            request.Controls.AddRange(new Control[]{remoteId,remoteCode,join,history});
            direct.Controls.Add(request);
            assistTimer.Tick+=async(s,e)=>{assistTimer.Stop();if(assisting)await EndAssist("等待超时，请重新生成临时码。");};
            Disposed+=(s,e)=>assistTimer.Dispose();
        }
        void UpdateAssist()
        {
            generate.Text=!assisting?"生成临时码":(hostBusy||peerReady)?"结束协助":"取消协助";
            history.Enabled=remoteId.Enabled=remoteCode.Enabled=join.Enabled=!assisting;
            account.Enabled=!assisting && user!=null;
            oneTime.Text=assisting && assistHosting?(assistAccepted?"已使用":assistCode??"准备中"):"未生成";
            if(user!=null)ShowDevices(deviceRows);
        }
        async Task BeginAssist(bool host)
        {
            if(HasSession || assistStopping || restoring)throw new InvalidOperationException("请等待当前操作完成后重试。");
            if(!DirectPeer.Elevated())throw new InvalidOperationException("请以管理员身份运行 Desklink 以启用直连网卡。");
            string id=host?assistID:Regex.Replace(remoteId.Input.Text,@"[\s-]","");
            string code=host?ApolloPairing.RandomPin()+ApolloPairing.RandomPin():remoteCode.Input.Text.Trim();
            if(!Regex.IsMatch(id??"",@"\A[0-9]{12}\z") || !Regex.IsMatch(code,@"\A[0-9]{8}\z"))
                throw new InvalidOperationException("请输入 12 位设备 ID 和 8 位临时连接码。");
            if(!host && id==assistID)throw new InvalidOperationException("请输入另一台电脑的设备 ID。");
            string ticket=Hex(Digest("Desklink/assist/1/"+id+"/"+code));
            remoteCode.Input.Clear();
            StopPeer();
            int generation=peerGeneration;
            assisting=true;assistHosting=host;assistAccepted=false;
            assistTarget=ticket.Substring(0,32);assistOther=host?null:id;assistPaired=false;
            sessionName=host?"等待对方输入临时码":"临时协助 · "+FormatNumber(id);
            assistStatus.Text="正在准备临时协助…";UpdateAssist();RefreshSession();
            Exception failure=null;
            try{
                if(host){
                    temporaryService=!HostLifetime.Managed;
                    await Task.Run(()=>HostLifetime.Prepare());
                    if(IsDisposed || generation!=peerGeneration)return;
                    await RevokeInvites();
                }
                if(IsDisposed || generation!=peerGeneration)return;
                receive=host;
                peer=new DirectPeer(host?assistTarget:ticket.Substring(32),null,host,evt=>{
                    if(IsDisposed || !IsHandleCreated)return;
                    try{BeginInvoke(new Action(async()=>{
                        if(generation!=peerGeneration || !assisting)return;
                        if(evt.kind=="online" && host)assistCode=code;
                        try{await OnPeerEvent(evt);}
                        catch(Exception){if(generation==peerGeneration)BeginInvoke(new Action(async()=>{if(generation==peerGeneration)await EndAssist("临时协助失败，请重新生成临时码。");}));}
                    }));}catch(InvalidOperationException){}
                },ticket,id,host?OwnerKey():null);
                assistTimer.Interval=host?300000:65000;assistTimer.Start();
            }catch(Exception error){failure=error;}
            if(failure!=null){await EndAssist("无法准备临时协助。");throw failure;}
        }
        static async Task RevokeInvites()
        {
            using(var limit=new System.Threading.CancellationTokenSource(6000))
            using(var admin=await ApolloPairing.Open(limit.Token)){
                if(admin==null)throw new InvalidOperationException("请先在「此电脑」绑定已有的接入配置。");
                await admin.RevokeTemporary(limit.Token);
            }
        }
        async Task<bool> AssistEvent(PeerEvent evt)
        {
            switch(evt.kind){
                case "online":
                    assistStatus.Text=assistHosting?"临时码 5 分钟有效，只能使用一次。等待对方连接…":"已发出请求，等待对方在电脑上确认。";
                    UpdateAssist();return true;
                case "assist-request":
                    if(!assistHosting || assistAccepted || confirmAssist!=null)return true;
                    assistCode=null;oneTime.Text="已验证";
                    assistTimer.Stop();assistTimer.Interval=60000;assistTimer.Start();
                    if(!Visible || WindowState==FormWindowState.Minimized){Show();WindowState=FormWindowState.Normal;Activate();}
                    var sender=peer;
                    bool approved=false;
                    using(var ask=new DeskDialog("允许临时远程控制？","对方未验证账号身份。允许后，对方可以查看屏幕并操作键盘和鼠标。仅在你主动邀请并确认对方身份后允许。",260,null,96,470)){
                        confirmAssist=ask;
                        var allow=DeskDialog.Action("允许一次",true);allow.DialogResult=DialogResult.OK;ask.Actions(allow);
                        ask.AcceptButton=null;ask.ActiveControl=ask.CancelButton as Control;
                        approved=ask.ShowDialog(this)==DialogResult.OK;
                        confirmAssist=null;
                    }
                    if(!assisting || assistStopping || peer!=sender)return true;
                    if(!approved){await EndAssist("已拒绝请求，临时码已失效。");return true;}
                    LocalSecrets.Save("assist-cleanup","pending");
                    assistAccepted=true;assistStatus.Text="已允许一次，正在连接…";UpdateAssist();peer.AcceptAssist();return true;
                case "assist-ready":
                    if(assistHosting || pending)return true;
                    pending=true;assistStatus.Text="对方已确认，正在建立直连…";
                    peer.Connect(assistTarget);RefreshSession();return true;
                case "incoming":
                    if(!assistHosting || !assistAccepted || hostBusy){await EndAssist("邀请无效。");return true;}
                    break;
                case "ready":
                    assistStatus.Text="直连已建立，正在打开画面…";break;
                case "pair-pin":
                    if(!assistHosting || !assistAccepted || assistPaired || evt.session!=peerSession)return true;
                    assistPaired=true;break;
                case "video":
                    assistTimer.Stop();assistStatus.Text="对方正在控制本机。点击「结束协助」可立即断开。";break;
                case "assist-exhausted":await EndAssist("临时码错误次数已达上限，请重新生成。");return true;
                case "signal-error":case "exited":case "closed":case "busy":case "offline":case "error":
                    await EndAssist(evt.detail=="HTTP 409"?"设备 ID 或临时码无效、已使用或已过期。":
                        evt.detail=="no direct UDP path"?"无法建立直连，请检查网络后重新邀请。":"临时协助已断开，请重新生成临时码。");return true;
                case "lock-after":case "wallpaper":case "presence":case "check-update":case "update-status":return true;
            }
            return false;
        }
        async Task EndAssist(string notice)
        {
            if(!assisting || assistStopping)return;
            assistStopping=true;ending=true;streamAttempt++;assistTimer.Stop();
            if(confirmAssist!=null)confirmAssist.Close();
            bool host=assistHosting;
            if(peer!=null)try{peer.Disconnect();}catch(Exception){}
            CloseClient();StopPeer();
            try{
                if(host && Availability.Running() && assistAccepted){
                    try{await RevokeInvites();LocalSecrets.Clear("assist-cleanup");}
                    catch{temporaryService=true;notice="临时配对未能清理，已请求停止接入。请检查本机服务。";}
                }
                if(temporaryService)await StopAccess();
                if(host)hostClients=new ApolloPairing.ClientInfo[0];
            }catch(Exception error){notice=error.GetBaseException().Message;}
            finally{
                temporaryService=assisting=assistHosting=assistStopping=assistAccepted=false;
                assistCode=assistTarget=assistOther=null;
            }
            if(IsDisposed)return;
            assistStatus.Text=status.Text=notice;UpdateAssist();RefreshSession();
            if(user!=null && !HasSession)try{await StartPeer(AutoReceive());}catch(Exception){if(!IsDisposed)status.Text="请刷新设备列表以恢复同账号连接。";}
        }
    }
}
