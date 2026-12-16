using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyTitle("Desklink")]
[assembly:System.Reflection.AssemblyProduct("Desklink")]

namespace DeskLink
{
    internal sealed partial class Desk : Form
    {
        readonly DoveAccount accounts = new DoveAccount();
        DoveUser user;
        Profile profile=Profile.Restore(LocalSecrets.Get("stream-profile"));
        readonly InputWell addressField = new InputWell("被控电脑地址",0,253);
        TextBox address {get{return addressField.Input;}}
        bool showStats=LocalSecrets.Get("stream-stats")!="off";
        readonly Label status = new Label { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(630, 0) };
        readonly Button account = new AccountButton();
        readonly ScrollViewport bodyScroll=new ScrollViewport {Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Theme.Canvas};
        readonly FlowLayoutPanel body = new FlowLayoutPanel { AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink,
            FlowDirection=FlowDirection.TopDown, WrapContents=false,Margin=Padding.Empty };
        Process client;
        RemoteWindow sessionWindow;
        RemoteWindow.EngineWindowFilter clientWindowFilter;
        Timer clientWatcher;
        bool busy;

        public Desk()
        {
            BuildWindow();
        }
        static void Style(Button btn)
        {
            btn.AutoSize = false;
            using(var font=new Font("Microsoft YaHei UI",10))
                btn.Size = new Size(Math.Max(80,TextRenderer.MeasureText(btn.Text,font).Width+24),36);
            btn.FlatStyle = FlatStyle.Flat; btn.FlatAppearance.BorderSize=0;
            btn.Cursor = Cursors.Hand; btn.Margin = new Padding(0,0,8,0);
        }
        Button Button(string title, Func<Task> run)
        {
            var btn = new DeskButton { Text = title }; Style(btn);
            btn.Click += async (s,e) => await Busy(run); return btn;
        }
        async Task Busy(Func<Task> run)
        {
            if(busy || IsDisposed)return;
            busy=true;
            try { await run(); }
            catch (Exception e) { status.Text = "操作未完成：" + e.GetBaseException().Message; }
            finally {busy=false;}
        }
        bool ClientOpen { get { return sessionWindow!=null; } }
        string DesiredEntry(){
            return Profile.Restore(LocalSecrets.Get(deviceProfilePreference),profile).Virtual?"Virtual Display":"Desktop";
        }
        void RememberStream(bool success){
            if(playback==null || playback.ProfilePreference==null || assisting)return;
            try{
                string key="stream-ok-"+playback.ProfilePreference;
                if(success)LocalSecrets.Save(key,playback.Profile.Virtual?"Virtual Display":"Desktop");
                else LocalSecrets.Clear(key);
            }catch(Exception e){Debug.WriteLine(e.Message);}
        }
        async Task StartClient(string target, string peerAddress=null,string entries=null)
        {
            int attempt=streamAttempt;
            var activePeer=peer;
            string host=Profile.ValidateHost(peerAddress??address.Text);
            if(peerAddress==null) {
                if(restoringView && user==null)throw new InvalidOperationException("正在恢复账号，请稍候。");
                if(HasSession)throw new InvalidOperationException("请先结束当前连接。");
                if(user!=null){
                    var requestingUser=user;
                    var current=await accounts.Session();
                    if(IsDisposed || user!=requestingUser)return;
                    if(current==null || current.uid!=user.uid){
                        await ResetAccount();
                        throw new InvalidOperationException("会话已失效，请重新登录。");
                    }
                }
            }
            long uid=assisting || user==null?0:user.uid;
            string exe=await Task.Run(()=>Kit.Client(uid));
            if(IsDisposed || attempt!=streamAttempt ||
                (peerAddress!=null?(peer!=activePeer || ending || !pending):HasSession))return;
            var preference=peerAddress==null?null:deviceProfilePreference;
            var selected=preference==null?profile:Profile.Restore(LocalSecrets.Get(preference),profile);
            selected=selected.ForScreen(Screen.FromControl(this).Bounds.Size);
            if(assisting)selected=selected.WithHidden(false);
            string folder=Kit.ProfileFolder(uid);
            sessionName=target??host;
            sessionWindow=new RemoteWindow(sessionName,selected,peerAddress!=null,showStats);
            ConfigureRemoteWindow();

            RefreshSession();
            try {
                if(peerAddress==null)entries=await DesktopList(exe,host,folder);
                if(peerAddress==null && !HasEntry(entries,"Desktop") && !HasEntry(entries,"Virtual Display")){
                    if(IsDisposed || attempt!=streamAttempt)return;
                    bool paired=await PairDirect(exe,host,folder);
                    if(IsDisposed || attempt!=streamAttempt)return;
                    if(!paired){await DisconnectSession();return;}
                    entries=null;
                }
                if(IsDisposed || attempt!=streamAttempt || sessionWindow==null)return;
                if(selected.Virtual && entries!=null && !HasEntry(entries,"Virtual Display"))
                    throw new InvalidOperationException("对方没有可用的虚拟屏。请检查 Apollo 虚拟显示器驱动，或关闭「使用独占虚拟屏」。");
                if(IsDisposed || attempt!=streamAttempt || sessionWindow==null)return;
                var wire=await PrepareDisplay(selected,peerAddress!=null);
                if(IsDisposed || attempt!=streamAttempt || sessionWindow==null || ending)return;
                playback=new Playback {Wire=wire,Host=host,Executable=exe,Folder=folder,Tunnel=peerAddress!=null,Profile=selected,
                    ProfilePreference=preference,Sound=playSound,Mbps=selected.Rate(preference!=null && LocalSecrets.Get(preference)==null?null:preference),
                    Compatible=LocalSecrets.Get("software-decode")=="on"};
                LaunchPlayback();RefreshSession();
                if(PeerSupportsLock)SendLockPreference();
            } catch {
                CloseClient();
                if(peerAddress==null){sessionName=null;RefreshSession();}
                throw;
            }
        }
        void LaunchPlayback()
        {
            incomingFps=null;
            incomingKbps=null;
            sessionWindow.TargetMbps=playback.Mbps;
            client=QuietMoonlight(playback.Executable,playback.Wire.Arguments(playback.Host,playback.Tunnel,playback.Compatible,playback.Mbps),playback.Folder,playback.Sound);
            RemoteWindow.AllowClientActivation(client.Id);
            clientWindowFilter=new RemoteWindow.EngineWindowFilter(client);
            client.BeginOutputReadLine();
            client.BeginErrorReadLine();
            var helpAt=DateTime.UtcNow.AddSeconds(6);
            var deadline=DateTime.UtcNow.AddSeconds(30);
            bool offered=false,extended=false;
            string failure=playback.Profile.Virtual?"虚拟屏未启动。请检查对方虚拟显示驱动，或关闭「使用独占虚拟屏」后重连。":"桌面未启动。下次连接将重新检查配对和桌面入口。";
            var starting=client;
            bool sawVideo=false;
            starting.Exited+=(s,e)=>{
                try {
                    BeginInvoke(new Action(async()=>{
                        if(IsDisposed || client!=starting)return;
                        if(!sawVideo)RememberStream(false);
                        await DisconnectSession();
                        if(!IsDisposed && !sawVideo && !HasSession)status.Text=failure;
                    }));
                } catch(InvalidOperationException) {}
            };
            starting.EnableRaisingEvents=true;
            clientWatcher=new Timer {Interval=50};
            clientWatcher.Tick+=async(s,e)=>{
                if(client!=starting || sessionWindow==null)return;
                bool exited=starting.HasExited;
                if(promptOpen && !exited && deadline<DateTime.UtcNow.AddSeconds(1) && !extended){deadline=DateTime.UtcNow.AddSeconds(30);extended=true;}
                if(!exited)sessionWindow.CheckVideo(client,!promptOpen);
                if(sessionWindow.Streaming){
                    if(assisting){
                        assistTimer.Stop();RememberAssist();
                        assistStatus.Text="临时协助中。关闭远程画面或点击「结束协助」可断开。";
                        UpdateAssist();
                    }
                    if(promptOpen){
                        RemoteWindow.EngineWindowFilter.ShowPrompt(starting,false);
                        clientWindowFilter=new RemoteWindow.EngineWindowFilter(starting);
                    }
                    promptOpen=promptAvailable=false;
                    RememberStream(true);BeginDisplayPulse();sawVideo=true;clientWatcher.Dispose();clientWatcher=null;RefreshSession();
                } else if(!exited && !offered && DateTime.UtcNow>=helpAt){
                    offered=promptAvailable=true;
                    status.Text="等待远程画面，可在「我的设备」查看启动提示。";
                    RefreshSession();
                } else if(exited || DateTime.UtcNow>deadline) {
                    RememberStream(false);
                    await DisconnectSession();
                    if(!IsDisposed && !HasSession)status.Text=failure;
                }
            };
            clientWatcher.Start();
        }
        bool promptAvailable,promptOpen;
        void ViewStartupPrompt(){
            if(!promptAvailable || client==null || client.HasExited || sessionWindow==null || sessionWindow.Streaming)return;
            if(clientWindowFilter!=null){clientWindowFilter.Dispose();clientWindowFilter=null;}
            promptOpen=RemoteWindow.EngineWindowFilter.ShowPrompt(client,true);
            if(!promptOpen){
                clientWindowFilter=new RemoteWindow.EngineWindowFilter(client);
                status.Text="暂无额外提示，仍在等待对方桌面。";
            }
        }
        void CloseClient()
        {
            promptOpen=promptAvailable=false;
            if(clientWatcher!=null){clientWatcher.Dispose();clientWatcher=null;}
            EndDisplayPulse();EndExchange();
            var window=sessionWindow;sessionWindow=null;
            var process=client;client=null;
            if(process!=null) {
                try {EndQuiet(process,window!=null && window.RequestCloseVideo());}
                catch(System.ComponentModel.Win32Exception) {}
                finally {process.Dispose();}
            }
            if(clientWindowFilter!=null){clientWindowFilter.Dispose();clientWindowFilter=null;}
            if(window!=null)window.Dispose();
        }
        async Task Account()
        {
            if(assisting)throw new InvalidOperationException("请先结束临时协助。");
            if (user != null)
            {
                using(var dialog=DeskDialogs.Account(user,deviceRows,LocalId(),id=>online.Contains(id)?"在线":signedIn.Contains(id)?"已登录":signalUp?"离线":"同步中"))
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(HasSession)throw new InvalidOperationException("请先结束当前会话，再退出登录。");
                LocalSecrets.Clear("session");
                await Task.WhenAll(ResetAccount(),accounts.Logout());
                status.Text="已退出账号。";return;
            }
            using (var login=DeskDialogs.Login(async (name,password)=>{user=await accounts.Login(name,password);}))
                if(login.ShowDialog(this)!=DialogResult.OK)return;
            account.Text = user.username; status.Text="";
            LocalSecrets.Save("session",accounts.SessionCookie());
            await ConnectOnLogin();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { DisposeBackground();CloseClient();StopPeer();accounts.Dispose(); }
            base.Dispose(disposing);
        }
    }
    internal static class App
    {
        [STAThread] static int Main(string[] args)
        {
            if(args.Length==2 && args[0]=="--exchange")return Exchange.Run(args[1]);
            if(args.Length==4 && args[0]=="--apollo-lifetime")
                return HostLifetime.Watch(args[1],args[2],args[3]);
            if (args.Length == 1 && (args[0] == "--enable-access" || args[0] == "--disable-access"))
                return Availability.SetElevated(args[0] == "--enable-access");
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            if(args.Length==4 && args[0]=="--apply-update") return Updates.Apply(args[1],args[2],args[3]);
            if(args.Length==2 && args[0]=="--install")return Startup.Install(args[1]);
            if(!Startup.Installed || !DirectPeer.Elevated())return Startup.OpenInstalled();
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            bool created;
            using(var bell=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,Startup.Bell,out created)) {
                if(!created){bell.Set();return 0;}
                try {
                    using(var desk=new Desk()) {
                        desk.Background(args.Length==1 && args[0]=="--background",bell);
                        if(args.Length==1 && args[0]=="--update-failed")desk.NotifyUpdateFailure();
                        Application.Run(desk);
                    }
                } finally {
                    ComponentJob.Close();
                    HostLifetime.Stop(true);
                }
            }
            return 0;
        }
    }
}
