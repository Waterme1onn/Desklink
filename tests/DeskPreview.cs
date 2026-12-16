using System;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using DeskLink;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.IO;

internal static class DeskPreview
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,int op);
    [DllImport("SDL2.dll")] static extern int SDL_Init(uint flags);
    [DllImport("SDL2.dll")] static extern IntPtr SDL_CreateWindow(string title,int x,int y,int w,int h,uint flags);
    [DllImport("SDL2.dll")] static extern int SDL_PollEvent(IntPtr evt);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,int flags);
    [DllImport("SDL2.dll")] static extern void SDL_DestroyWindow(IntPtr window);
    [DllImport("SDL2.dll")] static extern void SDL_Quit();
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rectangle r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h,int index);
    internal static void WaitPaint(){Pump(300);}
    static void Pump(int ms){
        var timer=Stopwatch.StartNew();
        do {Application.DoEvents();Thread.Sleep(10);}while(timer.ElapsedMilliseconds<ms);
    }
    static Rectangle Area(IntPtr h){
        Rectangle r;Point p=Point.Empty;
        GetClientRect(h,out r);ClientToScreen(h,ref p);
        return new Rectangle(p,r.Size);
    }
    static void CheckSdl(string folder){
        var log=Path.Combine(folder,"session-test.log");
        File.WriteAllText(log,"");
        using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--sdl-child"){UseShellExecute=false}))
        try{
            for(int i=0;i<60 && child.MainWindowHandle==IntPtr.Zero && !child.HasExited;i++){Pump(50);child.Refresh();}
            var h=child.MainWindowHandle;
            if(h==IntPtr.Zero){Environment.ExitCode=1;return;}
            using(var session=new RemoteWindow("SDL",Profile.All[0],true,true)){
                session.Attach(h);Pump(250);
                var screen=Screen.FromHandle(h).Bounds;
                for(int i=0;i<3;i++){
                    if(i==1){ShowWindow(h,3);Pump(250);}
                    if(i==2){ShowWindow(h,9);Pump(250);}
                    var original=Area(h);
                    var style=GetWindowLongW(h,-16);
                    File.AppendAllText(log,"original "+original+" display "+screen+"\n");
                    session.ToggleFullscreen();Pump(100);
                    if(i==2){
                        // Simulate a player restoring its decorated style after a resize event.
                        SetWindowLongW(h,-16,style);
                        SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x37);
                    }
                    Pump(1100);
                    var bottom=WindowFromPoint(new Point(screen.Left+screen.Width/2,screen.Bottom-3))==h;
                    File.AppendAllText(log,"full "+Area(h)+" style "+GetWindowLongW(h,-16).ToString("X")+" bottom "+bottom+"\n");
                    if(Area(h)!=screen || !bottom)Environment.ExitCode=3;
                    session.ToggleFullscreen();
                    if(i==2){
                        Pump(30);
                        SetWindowLongW(h,-16,(style&~0x00CF0000)|unchecked((int)0x80000000));
                        SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x37);
                    }
                    Pump(250);
                    if((GetWindowLongW(h,-16)&0x00CF0000)!=(style&0x00CF0000))Environment.ExitCode=6;
                    File.AppendAllText(log,"restored "+Area(h)+"\n");
                    if(!session.Streaming || Area(h)!=original)Environment.ExitCode=4;
                }
            }
        }finally{if(!child.HasExited){child.Kill();child.WaitForExit();}}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    static void CheckSession(string folder)
    {
        using(var graphic=GuideView.ShortcutGraphic())graphic.Save(System.IO.Path.Combine(folder,"keys.png"));
        using(var preview=new Form {Width=900,Height=520,StartPosition=FormStartPosition.CenterScreen,
            BackColor=System.Drawing.Color.FromArgb(37,44,64)})
        using(var window=new RemoteWindow("演示电脑",Profile.All[0],true,true)){
            preview.Show();
            preview.Activate();
            window.TargetMbps=12;
            window.Attach(preview.Handle);
            window.UpdateMetrics(42,56,10834);
            Application.DoEvents();
            var original=preview.Bounds;
            foreach(Form form in Application.OpenForms){
                var bar=form as SessionOverlay;
                if(bar==null)continue;
                using(var bitmap=new System.Drawing.Bitmap(bar.Width,bar.Height)){
                    bar.DrawToBitmap(bitmap,bar.ClientRectangle);
                    bitmap.Save(System.IO.Path.Combine(folder,"overlay.png"));
                }
                if(GetForegroundWindow()!=preview.Handle){Environment.ExitCode=2;return;}
                SendMessage(bar.Handle,0x312,(IntPtr)Keys.F11,IntPtr.Zero);
                if(preview.Bounds!=Screen.FromHandle(preview.Handle).Bounds)Environment.ExitCode=3;
                SendMessage(bar.Handle,0x312,(IntPtr)Keys.H,IntPtr.Zero);
                if(window.OverlayEnabled || !bar.Reopen.Visible)Environment.ExitCode=6;
                SendMessage(bar.Handle,0x312,(IntPtr)Keys.H,IntPtr.Zero);
                if(!window.OverlayEnabled || !bar.Toggle.Visible)Environment.ExitCode=7;
                SendMessage(bar.Handle,0x312,(IntPtr)Keys.Escape,IntPtr.Zero);
                if(!window.Streaming || original!=preview.Bounds)Environment.ExitCode=4;
                return;
            }
            Environment.ExitCode=5;
        }
    }
    static void TestCopies(string root,string folder,Point icon,Point blank){
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var type=typeof(ExchangePanel);
        var forward=new System.Collections.Generic.Queue<string>();
        var reverse=new System.Collections.Generic.Queue<string>();
        using(var controller=new ExchangePanel(new IntPtr(1),"1920x1080",forward.Enqueue))
        using(var host=new ExchangePanel(IntPtr.Zero,"",reverse.Enqueue)){
            foreach(var endpoint in new[]{controller,host}){type.GetField("enabled",flags).SetValue(endpoint,true);type.GetField("remoteEnabled",flags).SetValue(endpoint,true);}
            var bytes=new byte[501001];new Random(100).NextBytes(bytes);
            string file=Path.Combine(root,"sample.bin"),copied=Path.Combine(folder,"sample.bin");
            File.WriteAllBytes(file,bytes);
            var monitor=Screen.PrimaryScreen.Bounds;
            if(!monitor.Contains(icon) || !monitor.Contains(blank))throw new InvalidOperationException();
            var pos=ExplorerDrop.Map(monitor,icon);
            Action pump=()=>{
                for(int i=0;i<400;i++){
                    Pump(10);
                    while(forward.Count>0)type.GetMethod("Receive",flags).Invoke(host,new object[]{forward.Dequeue()});
                    while(reverse.Count>0)type.GetMethod("Receive",flags).Invoke(controller,new object[]{reverse.Dequeue()});
                    var job=type.GetField("job",flags);
                    if(job.GetValue(host)==null && job.GetValue(controller)==null && forward.Count+reverse.Count==0)return;
                }
                throw new TimeoutException();
            };
            var returned=Path.Combine(root,"TestFolder (2)");
            try{
                type.GetMethod("Pack",flags).Invoke(controller,new object[]{Guid.NewGuid().ToString("N"),new[]{file},"f",pos});
                pump();
                if(!System.Linq.Enumerable.SequenceEqual(bytes,File.ReadAllBytes(copied)))throw new InvalidDataException();
                Pump(300);
                type.GetMethod("RequestRemote",flags).Invoke(controller,new object[]{pos,root});
                pump();
                if(!System.Linq.Enumerable.SequenceEqual(bytes,File.ReadAllBytes(Path.Combine(returned,"sample.bin"))))throw new InvalidDataException();
            }finally{
                File.Delete(file);File.Delete(copied);File.Delete(Path.Combine(returned,"sample.bin"));
                if(Directory.Exists(returned))Directory.Delete(returned);
            }
        }
    }
    [STAThread] static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--exchange"){Environment.ExitCode=Exchange.Run(args[1]);return;}
        Application.EnableVisualStyles();
        if(args.Length==1 && args[0]=="--notice-test"){
            var area=new Rectangle(100,100,500,180);
            using(var background=new Form{StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.None,Bounds=area,BackColor=Color.MediumSeaGreen,ShowInTaskbar=false})
            using(var sample=new PrivacyScreen(area)){
                background.Show();background.Update();Pump(150);
                if(!sample.ShowNotice())Environment.ExitCode=21;
                Pump(350);
                if(!sample.Ready)Environment.ExitCode=22;
                using(var pixel=new Bitmap(1,1)){
                    using(var g=Graphics.FromImage(pixel)){
                        var screen=GetDC(IntPtr.Zero);var dest=g.GetHdc();
                        try{if(!BitBlt(dest,0,0,1,1,screen,area.Left+30,area.Top+30,0x40CC0020))Environment.ExitCode=24;}
                        finally{g.ReleaseHdc(dest);ReleaseDC(IntPtr.Zero,screen);}
                    }
                    if(pixel.GetPixel(0,0).ToArgb()!=background.BackColor.ToArgb())Environment.ExitCode=23;
                }
            }
            return;
        }
        if(args.Length==1 && args[0]=="--display-read"){
            var current=ExclusiveDisplay.Read();
            var physical=ExclusiveDisplay.Physical();
            Environment.ExitCode=current==null?21:physical==null?22:0;
            return;
        }
        if(args.Length==1 && args[0]=="--folder-test"){
            var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Desklink-"+Guid.NewGuid().ToString("N")));
            dynamic view=null;
            try{
                string item=Directory.CreateDirectory(Path.Combine(root.FullName,"TestFolder")).FullName;
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                shell.Open(root.FullName);
                for(int i=0;i<40 && view==null;i++){
                    Pump(150);
                    foreach(dynamic window in shell.Windows()){
                        try{if((string)window.Document.Folder.Self.Path==root.FullName)view=window;}catch(Exception){}
                    }
                }
                if(view==null){Environment.ExitCode=11;return;}
                Pump(500);
                IntPtr hwnd=new IntPtr((long)view.HWND);
                var top=System.Windows.Automation.AutomationElement.FromHandle(hwnd);
                var node=top.FindFirst(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty,"TestFolder"));
                if(node==null){Environment.ExitCode=12;return;}
                var point=node.GetClickablePoint();
                var hit=new Point((int)point.X,(int)point.Y);
                if(ExplorerDrop.Resolve(hit,true)[0]!=item || ExplorerDrop.Resolve(hit,false)[0]!=item)Environment.ExitCode=13;
                var r=Area(hwnd);
                var pt=new Point(r.Right-80,r.Bottom-90);
                if(ExplorerDrop.Resolve(pt,false)[0]!=root.FullName)Environment.ExitCode=14;
                TestCopies(root.FullName,item,hit,pt);
            }catch(Exception e){File.WriteAllText(Path.Combine(Application.StartupPath,"folder-check.log"),e.GetType().Name+" "+e.StackTrace);Environment.ExitCode=15;}
            finally{
                if(view!=null && (string)view.Document.Folder.Self.Path==root.FullName)view.Quit();
                Pump(150);
                var test=Path.Combine(root.FullName,"TestFolder");
                if(Directory.Exists(test))Directory.Delete(test);
                root.Delete();
            }
            return;
        }
        if(args.Length==1 && args[0]=="--channel"){
            using(var form=new Form())
            using(var channel=new Exchange()){
                form.Show();
                int result=99;
                channel.Start(form,form.Handle,"1920x1080",line=>result=line==null?9:0);
                for(int i=0;i<100 && result==99;i++)Pump(100);
                Environment.ExitCode=result;
            }
            return;
        }
        if(args.Length==1 && args[0]=="--sdl-child"){
            if(SDL_Init(32)!=0)return;
            var h=SDL_CreateWindow("Preview - Moonlight",100,100,900,520,0x24);
            if(h!=IntPtr.Zero){
                var evt=Marshal.AllocHGlobal(128);
                for(int i=0;i<1000;i++){while(SDL_PollEvent(evt)>0){}Thread.Sleep(10);}
                Marshal.FreeHGlobal(evt);
                SDL_DestroyWindow(h);
            }
            SDL_Quit();return;
        }
        if(args.Length==2 && args[0]=="--sdl-check"){CheckSdl(args[1]);return;}
        Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==1 && args[0]=="--invite-check"){
            using(var demo=new Desk()){
                demo.Shown+=async(s,e)=>{
                    try{Environment.ExitCode=await demo.TestInvitation();}
                    catch(Exception){Environment.ExitCode=10;}
                    finally{demo.Close();}
                };
                Application.Run(demo);
            }
            return;
        }
        if(args.Length==2 && args[0]=="--cards"){
            using(var demo=new Desk()){
                demo.PreviewAccessChange=(on)=>Task.FromResult(0);
                demo.ShowAccessPreview(true);
                demo.Show();
                demo.PreviewCards(args[1]);
            }
            return;
        }
        if(args.Length==2 && args[0]=="--session-check"){CheckSession(args[1]);return;}
        using(var bell=new EventWaitHandle(false,EventResetMode.AutoReset))
        using(var desk=new Desk()){
            desk.Text="Desklink · 界面验证";
            desk.PreviewAccessChange=(on)=>Task.FromResult(0);
            desk.ShowAccessPreview(true);
            desk.Page(args.Length>0 && args[0]=="--home"?0:3).GetAwaiter().GetResult();
            if(args.Length>0 && args[0]=="--session"){
                desk.Shown+=(s,e)=>{
                    var preview=new Form {Width=900,Height=520,StartPosition=FormStartPosition.CenterParent,
                        BackColor=System.Drawing.Color.FromArgb(37,44,64)};
                    preview.Show(desk);
                    var window=new RemoteWindow("演示电脑",Profile.All[0],true,true);
                    window.TargetMbps=12;window.UpdateMetrics(42,56,10834);
                    window.Attach(preview.Handle);
                    window.Disconnect+=()=>preview.Close();
                    preview.FormClosed+=(owner,args2)=>window.Dispose();
                };
            }
            if(Array.IndexOf(args,"--tray")>=0)desk.Background(false,bell,false);
            Application.Run(desk);
        }
    }
}

namespace DeskLink
{
    internal sealed partial class Desk
    {
        internal async Task<int> TestInvitation()
        {
            string testKey=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
            getOwnerKey=()=>testKey;
            remoteId.Input.Text="00000000";
            await Page(2);
            bool running=Availability.Running();
            generate.PerformClick();
            for(int i=0;i<160 && assisting && assistCode==null;i++)await Task.Delay(100);
            bool generated=assisting && assistCode!=null && assistCode.Length==8 && oneTime.Text==assistCode && assistID.Length==8;
            if(assisting)await EndAssist("测试完成");
            if(!generated)return 11;
            if(Availability.Running()!=running || HostLifetime.Managed)return 12;
            return 0;
        }
        internal void PreviewCards(string folder)
        {
            assistID="01234567";
            startupView=new AccountSnapshot {account=new DoveUser{uid=99999,username="夏日西瓜",createdAt="2026-10-25T12:00:00Z"}};
            user=startupView.account;
            signalUp=true;online.Add("demo-one");
            deviceVersions["demo-one"]="0.3.3";
            ShowDevices(new[]{new Device{id="demo-one",name="STUDIO-PC"},new Device{id="demo-two",name="WORKSTATION"},new Device{id="demo-three",name="OFFICE"}},"demo-two");
            Action<Form,string> shot=(form,file)=>{
                form.Refresh();
                using(var bmp=new Bitmap(form.Width,form.Height)){
                    form.DrawToBitmap(bmp,form.ClientRectangle);
                    bmp.Save(Path.Combine(folder,file+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            };
            pending=true;sessionName="STUDIO-PC";RefreshSession();
              foreach(int i in new[]{0,2,3}){
                Page(i).GetAwaiter().GetResult();
                Application.DoEvents();
                shot(this,"page"+i);
                  if(i==0)DeskPreview.WaitPaint();
            }
            using(var profile=DeskDialogs.Account(user,deviceRows,"demo-two",id=>online.Contains(id)?"在线":"离线")){
                profile.Show(this);DeskPreview.WaitPaint();shot(profile,"account");profile.Close();
            }
            using(var dlg=HardwareDialog(new Device{name="STUDIO-PC"},"在线","0.3.5",Profile.All[0],
                new HardwareInfo{Cpu="Intel Core i7-13700H",Gpu="Intel Iris Xe Graphics / NVIDIA GeForce RTX 4060 Laptop GPU",Ram="32 GB",SystemName="Windows 11  ·  26100  ·  64 位"},"示例设备配置")){
                dlg.Show(this);Application.DoEvents();shot(dlg,"details");dlg.Close();
            }
            using(var timer=new System.Windows.Forms.Timer {Interval=300}){
                timer.Tick+=(s,e)=>{
                    timer.Stop();
                    foreach(Form f in OwnedForms)if(f is DeskDialog){shot(f,"guide");f.Close();}
                    if(ActiveForm is DeskDialog)ActiveForm.Close();
                };
                timer.Start();
                ShowHelp().GetAwaiter().GetResult();
            }
        }
    }
}
