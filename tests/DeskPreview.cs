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
                    session.ToggleFullscreen();Pump(250);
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
    [STAThread] static void Main(string[] args)
    {
        Application.EnableVisualStyles();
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
            startupView=new AccountSnapshot {account=new DoveUser{uid=99999,username="Demo"}};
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
            foreach(int i in new[]{0,2,3}){
                Page(i).GetAwaiter().GetResult();
                Application.DoEvents();
                shot(this,"page"+i);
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
