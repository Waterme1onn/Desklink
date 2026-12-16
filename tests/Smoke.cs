using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DeskLink;

internal static class Smoke
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd,IntPtr hdc,uint flags);
    static void Capture(Form window,string path)
    {
        window.Refresh();
        using(var bitmap=new Bitmap(window.Width,window.Height)) {
            bool painted;
            using(var graphics=Graphics.FromImage(bitmap)) {
                graphics.Clear(Color.White);
                var dc=graphics.GetHdc();
                try {painted=PrintWindow(window.Handle,dc,0);} finally {graphics.ReleaseHdc(dc);}
            }
            if(!painted || bitmap.GetPixel(12,window.Height/2).ToArgb()==Color.Black.ToArgb())
                window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,window.Size));
            bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void TestDialogs(Form owner,string folder)
    {
        int calls=0;
        Exception failure=null;
        using(var login=DeskDialogs.Login((name,password)=>{
            Check(name=="desk-smoke" && password=="local-demo-only","dialog credentials");
            if(++calls==1)throw new InvalidOperationException("用户名或密码错误。");
            return Task.FromResult(0);
        })) {
            login.StartPosition=FormStartPosition.Manual;
            login.Location=new Point(-17800,-17800);
            var fields=login.Controls.OfType<InputWell>().Select(c=>c.Input).ToArray();
            var firstField=fields[0].Parent.Bounds;
            Check(!login.Controls.OfType<Label>().Any(label=>label.Bounds.IntersectsWith(firstField)),
                "dialog heading covers the username field");
            login.Shown+=(s,e)=>login.BeginInvoke(new Action(()=>{
                try {
                    if(folder!=null)Capture(login,Path.Combine(folder,"登录弹窗预览.png"));
                    login.AcceptButton.PerformClick();
                    Check(login.Controls.OfType<Label>().Any(label=>label.Text=="请输入用户名和密码。"),"blank field validation");
                    fields[0].Text="desk-smoke";fields[1].Text="local-demo-only";
                    login.AcceptButton.PerformClick();
                    Check(login.Controls.OfType<Label>().Any(label=>label.Text=="用户名或密码错误。"),"inline authentication feedback");
                    login.AcceptButton.PerformClick();
                } catch(Exception ex){failure=ex;login.DialogResult=DialogResult.Cancel;}
            }));
            var result=login.ShowDialog(owner);
            if(failure!=null)throw failure;
            Check(result==DialogResult.OK&&calls==2,"retry did not complete login");
        }
        if(folder==null)return;
        TextBox deviceName;DeskPicker ip;
        using(var pair=DeskDialogs.Device("工作电脑",new[]{"192.168.1.10"},out deviceName,out ip))
            SnapshotDialog(pair,owner,Path.Combine(folder,"设备绑定预览.png"));
        using(var update=new DeskDialog("更新已就绪","安装已校验的新版本，并重新启动 Dove Desk。",260,"\uE895")) {
            var submit=DeskDialog.Action("安装并重启",true);submit.Width=126;update.Actions(submit);
            SnapshotDialog(update,owner,Path.Combine(folder,"更新弹窗预览.png"));
        }
    }
    static void SnapshotDialog(Form dialog,Form owner,string path)
    {
        dialog.StartPosition=FormStartPosition.Manual;
        dialog.Location=new Point(-17800,-17800);
        dialog.Shown+=(s,e)=>dialog.BeginInvoke(new Action(()=>{Capture(dialog,path);dialog.Close();}));
        dialog.ShowDialog(owner);
    }
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    sealed class ApolloFixture : HttpMessageHandler
    {
        readonly bool configured;
        public string password;
        public bool changed;
        public bool removed;
        string pairedName;
        bool pinReleased;
        public ApolloFixture(bool configured){this.configured=configured;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var body=request.Content==null?null:new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
            var result=new HttpResponseMessage(HttpStatusCode.OK);
            switch(request.RequestUri.AbsolutePath) {
                case "/":
                    result.StatusCode=HttpStatusCode.TemporaryRedirect;
                    result.Headers.Location=new Uri(configured?"/login":"/welcome",UriKind.Relative);break;
                case "/api/password":
                    Check(!configured && ((string)body["newUsername"])=="dove-desk-local","existing Apollo credentials changed");
                    password=(string)body["newPassword"];
                    Check(password==((string)body["confirmNewPassword"]),"bootstrap credential mismatch");
                    result.Content=new StringContent("{\"status\":true}");break;
                case "/api/login":
                    Check((string)body["password"]==password,"invalid local Apollo login");break;
                case "/api/clients/list":
                    result.Content=new StringContent(pinReleased
                        ? "{\"status\":true,\"named_certs\":[{\"name\":\"Existing\",\"uuid\":\"one\"},{\"name\":\""+pairedName+"\",\"uuid\":\"two\"}]}"
                        : "{\"status\":true,\"named_certs\":[{\"name\":\"Existing\",\"uuid\":\"one\"}]}");break;
                case "/api/pin":
                    pairedName=(string)body["name"];
                    Check((string)body["pin"]=="1234","PIN not forwarded to local Apollo");
                    pinReleased=true; result.Content=new StringContent("{\"status\":true}");break;
                case "/api/clients/update":
                    Check((string)body["uuid"]=="two" && (int)body["perm"]==((7<<24)|(3<<11)) &&
                        (bool)body["allow_client_commands"]==false,"pair scope or permissions changed");
                    changed=true; result.Content=new StringContent("{\"status\":true}");break;
                case "/api/clients/unpair":
                    Check((string)body["uuid"]=="two","unrelated client removed");
                    removed=true;result.Content=new StringContent("{\"status\":true}");break;
                default: throw new Exception("unexpected Apollo request");
            }
            return result;
        }
    }
    static void TestAutomaticSetup()
    {
        string saved=null;
        var fresh=new ApolloFixture(false);
        using(var paired=ApolloPairing.Open(fresh,()=>saved,v=>saved=v,CancellationToken.None).GetAwaiter().GetResult()) {
            Check(saved!=null && saved==fresh.password,"managed Apollo password missing");
            paired.Complete("1234",new string('a',32),CancellationToken.None).GetAwaiter().GetResult();
            Check(fresh.changed,"new same-account device did not receive desktop access");
            paired.RevokeTemporary(CancellationToken.None).GetAwaiter().GetResult();
            Check(!fresh.removed,"normal pairings must survive temporary cleanup");
        }
        var temporary=new ApolloFixture(false);
        using(var session=ApolloPairing.Open(temporary,()=>null,v=>{},CancellationToken.None).GetAwaiter().GetResult()){
            session.Complete("1234",new string('a',32),CancellationToken.None,true).GetAwaiter().GetResult();
            session.RevokeTemporary(CancellationToken.None).GetAwaiter().GetResult();
            Check(temporary.removed,"temporary access must be revoked");
        }
        var existing=new ApolloFixture(true);
        using(var unchanged=ApolloPairing.Open(existing,()=>null,v=>{throw new Exception("existing credential overwritten");},
            CancellationToken.None).GetAwaiter().GetResult()) Check(unchanged==null,"existing Apollo treated as managed");
        var doc=new XmlDocument();
        const string Exe=@"C:\Program Files\Dove & Desk\DoveDesk.exe";
        doc.LoadXml(Startup.TaskXml("S-1-5-21-123",Exe));
        Check(Startup.AutostartFromTask(Startup.TaskXml("S-1-5-21-123",Exe)) &&
            !Startup.AutostartFromTask(Startup.TaskXml("S-1-5-21-123",Exe,false)),"Windows logon trigger can be switched off");
        Check(doc.GetElementsByTagName("Command")[0].InnerText==Exe && doc.GetElementsByTagName("LogonTrigger").Count==1,
            "startup task command");
        for(int i=0;i<32;i++)Check(System.Text.RegularExpressions.Regex.IsMatch(ApolloPairing.RandomPin(),"^[0-9]{4}$"),"PIN format");
    }
    static void TestUpdate()
    {
        var root=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"update-test");
        Directory.CreateDirectory(root);
        var archive=Path.Combine(root,"release.zip");
        using(var zip=ZipFile.Open(archive,ZipArchiveMode.Create))
            foreach(var name in new[]{"DoveDesk.exe","DovePeer.exe"}) {
                using(var writer=new StreamWriter(zip.CreateEntry(name).Open())) writer.Write("next");
            }
        var target=Path.Combine(root,"DoveDesk.exe");
        File.WriteAllText(target,"old");
        try {Updates.Replace(root,archive,new string('1',64));throw new Exception("Invalid archive accepted");} catch(InvalidDataException){}
        Check(File.ReadAllText(target)=="old","bad hash modified install");
        string digest;
        using(var hash=SHA256.Create()) digest=BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(archive))).Replace("-","");
        Updates.Replace(root,archive,digest);
        Check(File.ReadAllText(target)=="next" && File.ReadAllText(Path.Combine(root,"DovePeer.exe"))=="next","update swap");
    }
    [STAThread] static int Main(string[] args)
    {
        try { return Run(args); }
        catch(Exception e) { Console.Error.WriteLine(e.GetType().Name + " " + e.Message); return 1; }
    }
    static int Run(string[] args)
    {
        if(args.Length==2 && args[0]=="--job-owner")
        {
            using(var child=ComponentJob.Launch(new ProcessStartInfo(Application.ExecutablePath,"--job-child") {UseShellExecute=false}))
            {
                File.WriteAllText(args[1]+".pending",child.Id.ToString());
                File.Move(args[1]+".pending",args[1]);
                Thread.Sleep(15000);
            }
            return 1;
        }
        if(args.Length==1 && args[0]=="--job-child"){Thread.Sleep(15000);return 1;}
        TestAbruptExit();
        Check(Desk.AssistNumber(new string('a',64))=="63720928","stable short device ID matches worker");
        Check(Desk.RecentIds("123456789012,234567890123,broken,56789012","78901234").SequenceEqual(new[]{"78901234","56789012","67890123"}),"migrated ID history");
        Check(Desk.ShortId("0023 4567")=="00234567" && Desk.FormatNumber("00234567")=="0023 4567" &&
            Desk.ShortId("1234 0023 4567")=="00234567" && Desk.ShortId("123456789")==null,"leading zeros and legacy ID");
        Check(Desk.NewAssistCode().Length==8,"eight digit one-time code without streaming service");
        int probes=0;
        Desk.WaitForHost(()=>{
            if(++probes<3)throw new System.Net.Sockets.SocketException(10061);
            return Task.FromResult(0);
        },CancellationToken.None).GetAwaiter().GetResult();
        Check(probes==3,"host readiness retries local connection refused");
        Check(Desk.LanAddress(new byte[]{192,168,1,10}) && !Desk.LanAddress(new byte[]{198,18,0,1}),"ignore TUN addresses");
        var hardware=new HardwareInfo {Cpu="CPU",Gpu="GPU / 显卡",Ram="32 GB",SystemName="Windows 10"};
        Check(HardwareInfo.Decode(hardware.Encode()).Gpu==hardware.Gpu && HardwareInfo.Decode("bad")==null,"hardware data round trip");
        using(var testImage=new Bitmap(640,480)){
            using(var g=Graphics.FromImage(testImage))g.Clear(Color.Red);
            string hd=Wallpaper.PackHD(testImage);
            using(var thumb=Wallpaper.Decode(hd))Check(thumb.Width==1268 && thumb.Height==338 && thumb.GetPixel(85,33).R>230,"high resolution cover");
            string data=Wallpaper.Pack(testImage);
            using(var thumb=Wallpaper.Decode(data))Check(thumb.Width==240 && thumb.GetPixel(90,15).R>230 && !Wallpaper.Valid("bad"),"fixed thumbnail layout");
        }
        Check(Desk.HasEntry("Desktop\r\nVirtual Display\r\n","Virtual Display") && !Desk.HasEntry("Desktop 2","Desktop"),"exact launch entries");
        var dropArea=new Rectangle(-120,35,1400,800);var sample=new Point(190,272);
        Check(ExplorerDrop.Unmap(dropArea,ExplorerDrop.Map(dropArea,sample))==sample,"drop coordinate round trip");
        foreach(var bad in new[]{"..","../outside","/root","x:y","folder/CON.txt","folder/a. ","a\\b","a//b"}){
            bool rejected=false;try{TransferArchive.SafeName(bad);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"invalid transfer filename");
        }
        string copyRoot=Path.Combine(Path.GetTempPath(),"desklink-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copyRoot);
        try{
            string original=Path.Combine(copyRoot,"示例");
            Directory.CreateDirectory(Path.Combine(original,"空目录"));
            var sampleData=new byte[380123];new Random(1).NextBytes(sampleData);
            File.WriteAllBytes(Path.Combine(original,"data.bin"),sampleData);
            using(var archive=new MemoryStream()){
                TransferArchive.Pack(new[]{original},archive,CancellationToken.None);
                archive.Position=0;
                var dest=TransferArchive.Extract(archive,copyRoot,CancellationToken.None).Single();
                Check(dest.EndsWith(" (2)") && Directory.Exists(Path.Combine(dest,"空目录")) && File.ReadAllBytes(Path.Combine(dest,"data.bin")).SequenceEqual(sampleData),"folder copy collision");
                archive.Position=0;
                bool stopped=false;
                try{TransferArchive.Extract(archive,copyRoot,new CancellationToken(true));}catch(OperationCanceledException){stopped=true;}
                Check(stopped && Directory.GetDirectories(copyRoot).Length==2,"cancelled transfer cleanup");
            }
        }finally{Directory.Delete(copyRoot,true);}
        var published=new Version(0,3,10);
        Check(Desk.DeviceNeedsUpdate("0.3.9",published) && Desk.DeviceNeedsUpdate("0.2.16",published)
            && !Desk.DeviceNeedsUpdate("0.3.10",published) && !Desk.DeviceNeedsUpdate("0.3.11",published)
            && !Desk.DeviceNeedsUpdate("0.2.15",published) && !Desk.DeviceNeedsUpdate("",published)
            && !Desk.DeviceNeedsUpdate("0.3.9",null),"remote update button visibility");
        string currentNotes=Desk.UpdateNotes(null).Replace("\r\n","\n");
        string availableNotes=Desk.UpdateNotes(new ReleaseInfo{version="9.1.2",notes="新增内容"}).Replace("\r\n","\n");
        Check(availableNotes.StartsWith("v9.1.2 · 新版本\n新增内容") && availableNotes.EndsWith(currentNotes),"new notes precede current notes");
        Check(currentNotes.Contains("\n\nv0.2.10\n") && currentNotes.Contains("\n\nv0.2.0\n"),"previous versions follow current notes");
        var office=Profile.Restore("2560x1440@30");
        var follow=Profile.Restore("virtual-auto@60").ForScreen(new Size(2560,1440));
        Check(follow.Virtual && follow.Follow && follow.Kbps==20000 && follow.Arguments("localhost").Contains("\"Virtual Display\" --resolution 2560x1440") && follow.Arguments("localhost").Contains("--quit-after "),"virtual display and native resolution");
        Check(follow.ForScreen(new Size(3840,2160)).Kbps==45000 && Profile.Restore("3840x2160@120").Kbps==80000,"recommended rates");
        Check(office.Arguments("192.168.1.99",true,true).Contains("--resolution 2560x1440 --fps 30 --bitrate 12000") &&
            office.Arguments("192.168.1.99",true,true).Contains("--video-codec H.264 --video-decoder software") &&
            office.Arguments("192.168.1.99").Contains("--video-decoder auto"),"1440p30 and optional software decoding");
        Check(Profile.All.Single(p=>p.PreferenceKey=="2560x1440@60").Arguments("192.168.1.99").Contains("--no-frame-pacing --no-vsync"),
            "1440p uses low-latency presentation");
        var preferred=Profile.Restore("2560x1440@60");
        Check(preferred.Arguments("192.168.1.99",true,false,17).Contains("--bitrate 17000 ") &&
            preferred.RateKey(null)!=office.RateKey(null) && preferred.RateKey("device")!=preferred.RateKey(null),
            "custom bitrate units and preset isolation");
        Check(preferred.Resolution=="2560x1440" && preferred.Arguments("192.168.1.99").Contains("--no-game-optimization")
            && Profile.Restore("removed-profile")==Profile.All[0],"saved profile and locked-display launch flags");
        var area=new Rectangle(12,12,720,480);
        Check(RemoteWindow.OverlayLocation(area,RemoteWindow.ReadOverlayPosition("5000,7500"))==new Point(372,372)
            && RemoteWindow.ReadOverlayPosition("20000,0")==new Point(10000,0),"saved overlay placement and fallback");
        Check(Desk.PeerVersionMessage(Updates.Current.ToString(),"Home")==null &&
            Desk.PeerVersionMessage("0.2.8","Home").Contains("Home") &&
            Desk.PeerVersionMessage("0.2.8","Home").Contains("可继续连接") &&
            Desk.PeerVersionMessage("9.1.0","Home").StartsWith("这台电脑"),"remind only the lower version");
        foreach (var p in Profile.All)
        {
            var command = p.Arguments("192.168.1.99", true);
            Check(command.StartsWith("stream 192.168.1.99 Desktop ") && command.Contains("--bitrate " + p.Kbps)
                && command.Contains("--fps " + p.Fps) && command.Contains("--display-mode windowed") && command.Contains("--no-quit-after")
                && command.Contains("--no-performance-overlay"), p.Label);
        }
        var shadow=WindowShadow.Pixels(80,60,16);
        Check(shadow[30*80+15]==shadow[30*80+64] && shadow[15*80+40]==shadow[44*80+40]
            && shadow[15*80+40]==shadow[30*80+15] && shadow[30*80+15]!=0 && shadow[30*80+40]==0
            && shadow[30*80+9]!=(shadow[30*80+15]),"shadow symmetry, fade and transparent center");
        try { Profile.ValidateHost("pc --fps 240"); return 1; } catch (ArgumentException) {}
        TestUpdate();
        TestAutomaticSetup();
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        using(var graphic=GuideView.ShortcutGraphic())Check(graphic.Width==1440 && graphic.Height==864,"shortcut graphic");
        using(var editor=new StreamControls(540,Profile.All[0],null,new Size(2560,1440))){
            var picks=editor.Controls.OfType<DeskPicker>().ToArray();
            editor.Set(Profile.All[0].WithHidden(true));
            var resolution=picks.Single(p=>p.AccessibleName=="串流分辨率");
            Check(resolution.Enabled,"private resolution enabled");
            resolution.SelectItem("跟随主控屏幕");
            Check(editor.Selected.Follow && editor.Selected.Hidden && editor.Selected.Resolution=="2560x1440","follow controller monitor without enabling physical display");
            picks.Single(p=>p.AccessibleName=="帧率").SelectItem("90 FPS");
            Check(editor.Selected.Hidden && Profile.Restore(editor.Selected.PreferenceKey).Hidden,"remember cover");
            var shared=editor.Selected.WithHidden(false);
            Check(!Profile.Restore(shared.PreferenceKey).Hidden && !shared.WireProfile().Virtual,"shared desktop");
            var physical=Profile.All[0].WithHidden(true);
            var wire=physical.WireProfile();
            Check(!wire.Virtual && wire.Covered && wire.Resolution=="1920x1080" && Profile.Restore(physical.PreferenceKey).Hidden && !Profile.All[0].Hidden,"private stream retains selected resolution");
            Check(Profile.Restore(physical.PreferenceKey).Covered && wire.Arguments("localhost").Contains(" Desktop --resolution 1920x1080"),"cover streams physical desktop");
            Check(Profile.Restore("private-1920x1080@60").Virtual && !Profile.Restore("shared-1920x1080@60").Hidden,"existing screen choices migrate safely");
            var exclusive=physical.WithVirtual(true);
            Check(exclusive.WireProfile().Virtual && exclusive.Hidden && exclusive.WithVirtual(false).Covered && !exclusive.WithHidden(false).Virtual,"exclusive only when hidden");
            Check(Marshal.SizeOf(typeof(ExclusiveDisplay.Route))==72 && Marshal.SizeOf(typeof(ExclusiveDisplay.Mode))==64,"Windows display config ABI");
            var snapshot=new ExclusiveDisplay{Routes=new[]{new ExclusiveDisplay.Route{SourceMode=0,TargetMode=1},new ExclusiveDisplay.Route{SourceMode=2,TargetMode=3}},Modes=new[]{new ExclusiveDisplay.Mode{Kind=1},new ExclusiveDisplay.Mode{Kind=2},new ExclusiveDisplay.Mode{Kind=1,X=1920},new ExclusiveDisplay.Mode{Kind=2}}};
            var single=snapshot.SelectRoutes(p=>p.SourceMode==2,true);
            Check(single.Routes.Length==1 && single.Routes[0].SourceMode==0 && single.Routes[0].TargetMode==1 && single.Modes[0].X==0 && snapshot.Modes[2].X==1920,"virtual becomes sole origin without changing saved desktop");
            snapshot.Modes[0].Width=2560;snapshot.Modes[0].Height=1440;
            single.Modes[0].Width=1920;single.Modes[0].Height=1080;
            var layout=single.PreserveLayout(snapshot);
            Check(layout.Modes[0].Width==2560 && layout.Modes[0].Height==1440 && layout.Routes[0].TargetMode==uint.MaxValue && single.Modes[0].Width==1920,"retain desktop dimensions independently of stream");
            snapshot.Modes[0].Height=1600;
            Check(single.PreserveLayout(snapshot)==null,"avoid stretching different aspect ratios");
            Check(editor.Selected.Fps==90 && editor.Selected.Kbps==30000,"refresh recommendation on FPS change");
        }
        using(var mock=new Form {StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(55,55,640,410),ShowInTaskbar=false})
        using(var remote=new RemoteWindow("Preview",Profile.All[0],true,true)){
            mock.Show();
            var original=mock.Bounds;
            remote.TargetMbps=12;
            remote.Attach(mock.Handle);
            remote.UpdateMetrics(14,59,11420);
            var bar=Application.OpenForms.OfType<SessionOverlay>().Single();
            Check(bar.Controls.OfType<Label>().Any(l=>l.Text.Contains("59 FPS") && l.Text.Contains("11.4 Mbps")),"video stats");
            var clickButton=typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance);
            clickButton.Invoke(bar.HideButton,new object[]{EventArgs.Empty});
            remote.UpdateMetrics(25,30,9000);
            Check(remote.Streaming && !remote.OverlayEnabled && bar.Reopen.Visible && bar.Width==22 && bar.Opacity<.7 && !bar.Region.IsVisible(1,1) && bar.Region.IsVisible(2,22),"collapsed overlay keeps edge control");
            clickButton.Invoke(bar.Reopen,new object[]{EventArgs.Empty});
            Check(remote.OverlayEnabled && !bar.Reopen.Visible && bar.Width>100 && bar.Controls.OfType<Label>().Any(l=>l.Text.Contains("30 FPS")),"edge button restores live stats");
            if(GetForegroundWindow()!=mock.Handle)remote.ToggleFullscreen();else SendMessage(bar.Handle,0x312,(IntPtr)Keys.F11,IntPtr.Zero);
            Check(mock.Bounds==Screen.FromControl(mock).Bounds,"F11 fullscreen "+mock.Bounds+" expected "+Screen.FromControl(mock).Bounds+" focus "+mock.ContainsFocus+" "+bar.Full.AccessibleName);
            if(GetForegroundWindow()!=mock.Handle)remote.ToggleFullscreen();else SendMessage(bar.Handle,0x312,(IntPtr)Keys.Escape,IntPtr.Zero);
            Check(mock.Bounds==original && remote.Streaming,"Escape restores window without closing");
        }
        using(var icon=Brand.Icon(16))
        using(var bitmap=icon.ToBitmap()) {
            var basePixel=bitmap.GetPixel(8,2);
            Check(bitmap.Size==new Size(16,16)&&basePixel.A>200&&basePixel.B>basePixel.R,"native 16px tray icon");
        }
        using(var mark=Brand.Mark()) {
            var white=mark.GetPixel(65,110);
            var background=mark.GetPixel(128,27);
            Check(mark.Size==new Size(256,256)&&white.R>230&&white.G>230&&background.B>background.R,"sidebar logo rendering");
        }
        using(var slider=new BitrateSlider()) {
            slider.SetProfile(preferred,17);
            Check(slider.Value==17 && slider.AccessibleDescription.Contains("默认 20"),"custom rate and preset marker");
            slider.SetProfile(office,12);
            Check(slider.Value==12 && slider.AccessibleDescription.Contains("默认 12"),"changed rate marker");
        }
        using(var toggle=new AccessRow()) {
            toggle.IsOn=true;Check(toggle.IsOn&&toggle.AccessibleDescription.Contains("已开启"),"enabled state");
            toggle.IsOn=false;Check(!toggle.IsOn&&toggle.AccessibleDescription.Contains("已关闭"),"disabled state");
        }
        using (var form = new Desk()) {
            Check(form.Controls.Count > 0, "launch window");
            const BindingFlags sessionFields=BindingFlags.NonPublic|BindingFlags.Instance;
            typeof(Desk).GetField("assistID",sessionFields).SetValue(form,"01234567");
            var sessionCard=(System.Windows.Forms.Control)typeof(Desk).GetField("sessionCard",sessionFields).GetValue(form);
            var footer=sessionCard.Parent;
            form.Page(2).GetAwaiter().GetResult();
            var page=(Control)typeof(Desk).GetField("direct",sessionFields).GetValue(form);
            foreach(var card in page.Controls.OfType<DeskCard>().Take(2))
                foreach(var button in card.Controls.OfType<Button>())
                    Check(!card.Controls.OfType<Label>().Any(label=>label.Bounds.IntersectsWith(button.Bounds)),"unobstructed "+button.Text);
            Check(!sessionCard.Visible && !footer.Visible,"empty footer collapsed outside home");
            form.Page(0).GetAwaiter().GetResult();
            Check(sessionCard.Height==49 && footer.Height==49,"idle session card uses one line");
            var notice=(Label)typeof(Desk).GetField("status",sessionFields).GetValue(form);
            notice.Text="上一条提示";
            notice.Text="最新提示";
            Check(footer.Region!=null && !footer.Region.IsVisible(2,2) && footer.Region.IsVisible(65,24) && footer.Height==49,"rounded floating footer does not block its corners");
            var timer=(System.Windows.Forms.Timer)typeof(Desk).GetField("noticeTimer",sessionFields).GetValue(form);
            Check(timer.Enabled && timer.Interval==4000,"notice expires after four seconds");
            typeof(System.Windows.Forms.Timer).GetMethod("OnTick",sessionFields).Invoke(timer,new object[]{EventArgs.Empty});
            Check(!timer.Enabled && notice.Text=="" && footer.Height==49,"expired notice keeps session status");
            notice.Text="新提示";
            form.Page(1).GetAwaiter().GetResult();
            Check(!footer.Visible,"settings footer stays hidden when a notice is present");
            form.Page(0).GetAwaiter().GetResult();
            notice.Text="";
            Check(footer.Height==49,"empty notice takes no space");
            var onPeer=typeof(Desk).GetMethod("OnPeerEvent",sessionFields);
            notice.Text="对方正在处理另一条连接，或未能建立直连。";
            ((Task)onPeer.Invoke(form,new object[]{new PeerEvent {kind="incoming",session="old"}})).GetAwaiter().GetResult();
            Check(notice.Text=="","new connection clears stale notice");
            ((Task)onPeer.Invoke(form,new object[]{new PeerEvent {kind="superseded",session="old"}})).GetAwaiter().GetResult();
            Check(sessionCard.Height==49,"replaced handshake releases host");
            var receive=(Task)onPeer.Invoke(form,new object[]{new PeerEvent {kind="incoming",session="demo"}});
            receive.GetAwaiter().GetResult();
            var ready=(Task)typeof(Desk).GetMethod("OnPeerEvent",sessionFields).Invoke(form,new object[]{new PeerEvent {kind="ready",detail="answer",session="demo"}});
            ready.GetAwaiter().GetResult();
            ((Task)onPeer.Invoke(form,new object[]{new PeerEvent {kind="superseded",session="old"}})).GetAwaiter().GetResult();
            Check(sessionCard.Height==68,"late cleanup cannot reset the new connection");
            var video=(Task)typeof(Desk).GetMethod("OnPeerEvent",sessionFields).Invoke(form,new object[]{new PeerEvent {kind="video",session="demo"}});
            video.GetAwaiter().GetResult();
            var banner=(Label)typeof(Desk).GetField("sessionTitle",sessionFields).GetValue(form);
            notice.Text="检查更新完成";
            Check(banner.Text=="此电脑正被控制" && sessionCard.Height==68,"notice must not overwrite expanded session state");
            ((Task)typeof(Desk).GetMethod("DisconnectSession",sessionFields).Invoke(form,null)).GetAwaiter().GetResult();
            Check(banner.Text=="当前无远程会话","disconnect returns to idle");
            if (args.Length > 1) {
                form.ShowInTaskbar = false; form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(-20000,-20000); form.Show(); form.Update();
                Capture(form,args[1]);
                TestDialogs(form,Path.GetDirectoryName(args[1]));
                const BindingFlags fields=BindingFlags.NonPublic|BindingFlags.Instance;
                typeof(Desk).GetField("user",fields).SetValue(form,new DoveUser {uid=1,username="demo"});
                typeof(Desk).GetField("signalUp",fields).SetValue(form,true);
                ((HashSet<string>)typeof(Desk).GetField("online",fields).GetValue(form)).Add("home");
                ((System.Windows.Forms.Button)typeof(Desk).GetField("account",fields).GetValue(form)).Text="demo · 退出";
                typeof(Desk).GetMethod("ShowDevices",fields).Invoke(form,new object[]{new [] {
                    new Device {id="local",name="工作电脑"},new Device {id="home",name="家里的电脑"},new Device {id="other",name="备用笔记本"}
                },"local"});
                form.Update();
                Capture(form,Path.Combine(Path.GetDirectoryName(args[1]),"设备列表预览.png"));
                form.Hide();
            }
        }
        if(args.Length==0) {
            Console.WriteLine("PASS: standalone client checks (account integration skipped)");
            return 0;
        }
        using (var account = new DoveAccount(new Uri(args[0])))
        {
            Check(account.Session().GetAwaiter().GetResult() == null, "signed out");
            var user = account.Login("desk-smoke", "local-demo-only").GetAwaiter().GetResult();
            Check(user.uid > 0 && user.username == "desk-smoke", "sign in");
            DateTimeOffset registration;
            Check(DateTimeOffset.TryParse(user.createdAt,out registration),"registration date provided by existing account API");
            var id = Guid.NewGuid().ToString("N");
            var devices = account.Devices(new {op="bind", id=id, name="Desk",address="192.168.1.20"}).GetAwaiter().GetResult();
            Check(devices.Length == 1 && account.Devices().GetAwaiter().GetResult().Single().id == id, "device list");
            using (var second = new DoveAccount(new Uri(args[0]))) {
                second.Login("desk-smoke","local-demo-only").GetAwaiter().GetResult();
                Check(second.Devices().GetAwaiter().GetResult().Single().id == id,"second login sees existing device");
            }
            using (var other = new DoveAccount(new Uri(args[0]))) {
                other.Login("desk-other","local-demo-only").GetAwaiter().GetResult();
                Check(other.Devices(new {op="remove",id=id,uid=user.uid}).GetAwaiter().GetResult().Length == 0,"account isolation");
            }
            Check(account.Devices().GetAwaiter().GetResult().Single().id == id,"owner record survives");
            Check(account.Devices(new {op="remove",id=id}).GetAwaiter().GetResult().Length == 0, "unbind");
            account.Logout().GetAwaiter().GetResult();
            Check(account.Session().GetAwaiter().GetResult() == null, "sign out");
        }
        Console.WriteLine("PASS: auto-pair API, startup task, verified update swap, profile arguments, window and account isolation"); return 0;
    }

    static void TestAbruptExit()
    {
        string state=Path.Combine(Path.GetTempPath(),"desklink-job-"+Guid.NewGuid().ToString("N"));
        using(var owner=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--job-owner \""+state+"\"") {UseShellExecute=false}))
        {
            try
            {
                for(int i=0;i<100 && !owner.HasExited && !File.Exists(state);i++)Thread.Sleep(30);
                int id;
                if(!File.Exists(state) || !Int32.TryParse(File.ReadAllText(state),out id))
                    throw new InvalidOperationException("job test did not start a child");
                using(var child=Process.GetProcessById(id))
                {
                    owner.Kill();
                    Check(child.WaitForExit(5000),"Windows reaps Desklink components after forced exit");
                }
            }
            finally
            {
                if(!owner.HasExited){owner.Kill();owner.WaitForExit(5000);}
                File.Delete(state);
                File.Delete(state+".pending");
            }
        }
    }
}
