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
        Task preparingHost;
        System.Threading.CancellationTokenSource setupLifetime;
        internal static string NewAssistCode()
        {
            using(var rng=RandomNumberGenerator.Create()){
                var buf=new byte[4];
                uint number;
                do{rng.GetBytes(buf);number=BitConverter.ToUInt32(buf,0);}while(number>=4200000000u);
                return (number%100000000u).ToString("D8",System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        static byte[] Digest(string input)
        {
            using(var hash=SHA256.Create())return hash.ComputeHash(Encoding.ASCII.GetBytes(input));
        }
        static string Hex(byte[] data){return BitConverter.ToString(data).Replace("-","").ToLowerInvariant();}
        internal static string AssistNumber(string secret)
        {
            long n=0;
            foreach(byte b in Digest(secret).Take(6))n=n*256+b;
            return (n%100000000L).ToString("D8",System.Globalization.CultureInfo.InvariantCulture);
        }
        Func<string> getOwnerKey=OwnerKey;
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
        internal static string FormatNumber(string id){return id.Substring(0,4)+" "+id.Substring(4,4);}
        internal static string ShortId(string value)
        {
            string digits=Regex.Replace(value??"", @"[\s-]","");
            if(!Regex.IsMatch(digits,@"\A(?:[0-9]{4})?[0-9]{8}\z"))return null;
            return digits.Substring(digits.Length-8);
        }
        internal static string[] RecentIds(string saved,string add=null)
        {
            return new[]{add}.Concat((saved??"").Split(',')).Select(ShortId).Where(id=>id!=null).Distinct().Take(8).ToArray();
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
            const int left=21,second=318,action=510,actionWidth=132;
            var help=new DeskCard{Width=667,Height=206,Margin=new Padding(0,0,0,14)};
            help.Controls.Add(DeskDialog.Copy("邀请他人控制此电脑",21,18,410,27,13,true));
            help.Controls.Add(DeskDialog.Copy("只把 ID 和临时码告诉可信的人。对方申请后，还需你在本机确认。",21,48,619,23,9,false));
            help.Controls.Add(DeskDialog.Copy("本机设备 ID",left,80,183,20,9,false));
            help.Controls.Add(DeskDialog.Copy("临时连接码",second,80,173,20,9,false));
            ownNumber=DeskDialog.Copy("—",left,103,170,42,16,true);
            oneTime=DeskDialog.Copy("未生成",second,103,180,42,16,true);
            ownNumber.TextAlign=oneTime.TextAlign=ContentAlignment.MiddleLeft;
            oneTime.ForeColor=Theme.AccentDark;
            assistStatus=DeskDialog.Copy("ID 固定，临时码 5 分钟内有效，仅限一次。",left,154,622,42,9,false);
            var copy=Button("复制",()=>{Clipboard.SetText(assistID);status.Text="已复制本机 ID。";return Task.FromResult(0);});
            copy.SetBounds(205,104,92,40);
            generate=Button("生成临时码",()=>assisting?EndAssist("已结束临时协助。"):BeginAssist(true));
            generate.SetBounds(action,103,actionWidth,42);
            help.Controls.AddRange(new Control[]{ownNumber,copy,oneTime,generate,assistStatus});
            direct.Controls.Add(help);
            var request=new DeskCard {Width=667,Height=174,Margin=new Padding(0,0,0,14)};
            request.Controls.Add(DeskDialog.Copy("控制另一台电脑",21,18,410,27,13,true));
            request.Controls.Add(DeskDialog.Copy("无需登录。最近连接只记录设备 ID，不保存临时码。",left,48,action-left-14,22,9,false));
            history=Button("最近连接",PickRecent);history.SetBounds(action,20,actionWidth,40);
            ((DeskButton)history).Dropdown=true;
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
            if(!host && !DirectPeer.Elevated())throw new InvalidOperationException("请以管理员身份运行 Desklink 以启用直连网卡。");
            string id=host?assistID:ShortId(remoteId.Input.Text);
            string code=host?NewAssistCode():remoteCode.Input.Text.Trim();
            if(id==null || !Regex.IsMatch(code,@"\A[0-9]{8}\z"))
                throw new InvalidOperationException("请输入 8 位设备 ID 和 8 位临时连接码。");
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
                if(IsDisposed || generation!=peerGeneration)return;
                receive=false;
                peer=new DirectPeer(host?assistTarget:ticket.Substring(32),null,host,evt=>{
                    if(IsDisposed || !IsHandleCreated)return;
                    try{BeginInvoke(new Action(async()=>{
                        if(generation!=peerGeneration || !assisting)return;
                        if(evt.kind=="online" && host)assistCode=code;
                        try{await OnPeerEvent(evt);}
                        catch(Exception){if(generation==peerGeneration)BeginInvoke(new Action(async()=>{if(generation==peerGeneration)await EndAssist("临时协助失败，请重新生成临时码。");}));}
                    }));}catch(InvalidOperationException){}
                },ticket,id,host?getOwnerKey():null);
                assistTimer.Interval=host?300000:65000;assistTimer.Start();
            }catch(Exception error){failure=error;}
            if(failure!=null)await EndAssist("无法连接协助服务。"+failure.GetBaseException().Message);
        }
        void AssistDeadline(int ms)
        {
            assistTimer.Stop();assistTimer.Interval=ms;assistTimer.Start();
        }
        async Task PrepareConfirmedHost(DirectPeer sender)
        {
            if(!DirectPeer.Elevated()){
                await EndAssist("临时码已验证。请以管理员身份重启 Desklink 后再接受协助。");return;
            }
            sender.PreparingAssist();
            AssistDeadline(225000);
            sessionName=assistStatus.Text="已确认，正在准备本机串流服务…";
            RefreshSession();
            temporaryService=!HostLifetime.Managed;
            var lifetime=new System.Threading.CancellationTokenSource();
            setupLifetime=lifetime;
            string problem=null;
            try{
                preparingHost=Task.Run(()=>HostLifetime.Prepare());
                await preparingHost;
                if(IsDisposed || peer!=sender || assistStopping)return;
                await WaitForHost(()=>RevokeInvites(),lifetime.Token);
                if(IsDisposed || peer!=sender || assistStopping)return;
                LocalSecrets.Save("assist-cleanup","pending");
                receive=assistAccepted=true;
                AssistDeadline(90000);
                sessionName=assistStatus.Text="本机已就绪，正在连接…";
                UpdateAssist();sender.AcceptAssist();
            }catch(Exception error){problem="本机串流服务未就绪。"+error.GetBaseException().Message;}
            finally{if(setupLifetime==lifetime){setupLifetime=null;preparingHost=null;}lifetime.Dispose();}
            if(problem!=null && !IsDisposed && peer==sender && !assistStopping)await EndAssist(problem);
        }
        internal static async Task WaitForHost(Func<Task> probe,System.Threading.CancellationToken token)
        {
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            int delay=200;
            while(true){
                token.ThrowIfCancellationRequested();
                try{await probe();return;}
                catch(Exception error){
                    var cause=error.GetBaseException();
                    if(!(cause is System.Net.Sockets.SocketException || cause is System.IO.FileNotFoundException ||
                        cause is System.IO.DirectoryNotFoundException || cause is System.Net.WebException ||
                        cause is System.Threading.Tasks.TaskCanceledException))throw;
                    if(elapsed.Elapsed.TotalSeconds>=20)
                        throw new TimeoutException("请在「此电脑」检查 Apollo 服务及本机端口 47990。");
                }
                await Task.Delay(delay,token);
                delay=Math.Min(1000,delay*2);
            }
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
                    await PrepareConfirmedHost(sender);return true;
                case "assist-preparing":
                    if(!assistHosting){
                        AssistDeadline(230000);
                        sessionName=assistStatus.Text="对方已确认，正在准备串流服务…";RefreshSession();
                    }
                    return true;
                case "assist-ready":
                    if(assistHosting || pending)return true;
                    AssistDeadline(90000);
                    pending=true;sessionName=assistStatus.Text="对方已确认，正在建立直连…";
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
                case "hardware":case "lock-after":case "wallpaper":case "presence":case "check-update":case "update-status":return true;
            }
            return false;
        }
        async Task EndAssist(string notice)
        {
            if(!assisting || assistStopping)return;
            assistStopping=true;ending=true;streamAttempt++;assistTimer.Stop();
            if(setupLifetime!=null)setupLifetime.Cancel();
            var startup=preparingHost;
            if(confirmAssist!=null)confirmAssist.Close();
            bool host=assistHosting;
            if(peer!=null)try{peer.Disconnect();}catch(Exception){}
            CloseClient();StopPeer();
            try{
                if(startup!=null){try{await startup;}catch(Exception){}}
                if(host && assistAccepted && Availability.Running()){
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
