using System;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using DeskLink;

internal static class DeskPreview
{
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
        Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==2 && args[0]=="--session-check"){CheckSession(args[1]);return;}
        using(var bell=new EventWaitHandle(false,EventResetMode.AutoReset))
        using(var desk=new Desk()){
            desk.Text="Desklink · 界面验证";
            desk.PreviewAccessChange=(on)=>Task.FromResult(0);
            desk.ShowAccessPreview(true);
            desk.Page(args.Length>0 && args[0]=="--home"?0:2).GetAwaiter().GetResult();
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
