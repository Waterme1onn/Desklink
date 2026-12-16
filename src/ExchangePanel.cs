using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Specialized;
using System.Threading;
using Timer=System.Windows.Forms.Timer;

namespace DeskLink
{
    internal sealed partial class ExchangePanel:Form
    {
        readonly IntPtr video;
        readonly Size stream;
        readonly Action<string> wire;
        readonly Timer timeout=new Timer{Interval=1000};
        readonly Label label=new Label{ForeColor=Color.White,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        readonly Button close=new Button{Text="×",ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        readonly Button take=new Button{Text="接收",ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Visible=false};
        DropSurface surface;
        DateTime activity;
        bool clipboard,remoteClipboard,enabled,remoteEnabled,alive=true;
        bool Host{get{return video==IntPtr.Zero;}}
        string[] offered;
        string offerId,available;
        uint clipSequence;
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        sealed class Job:IDisposable{
            internal string Id,Kind,Destination;
            internal Stream Data;
            internal long Size,Sent,Ack;
            internal bool Sending,Finished;
            internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
            internal readonly SHA256 Hash=SHA256.Create();
            internal Job(string id){Id=id;}
            public void Dispose(){
                Cancel.Cancel();Hash.Dispose();
                if(Data!=null)Data.Dispose();
            }
        }
        Job job;
        internal ExchangePanel(IntPtr window,string resolution,Action<string> output){
            video=window;wire=output;
            if(!Host){
                var dims=resolution.Split('x');
                stream=new Size(int.Parse(dims[0]),int.Parse(dims[1]));
            }
            ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;BackColor=Color.FromArgb(31,41,66);Opacity=.96;
            Font=new Font("Microsoft YaHei UI",9);
            ClientSize=new Size(388,46);
            label.SetBounds(13,4,330,38);
            close.SetBounds(349,6,33,33);take.SetBounds(285,6,60,33);
            close.FlatAppearance.BorderSize=take.FlatAppearance.BorderSize=0;
            take.BackColor=Theme.AccentDark;
            Controls.AddRange(new Control[]{label,close,take});
            close.Click+=(s,e)=>{if(surface!=null)surface.Close();if(job!=null)Abort(null);available=null;Hide();};
            take.Click+=(s,e)=>{
                if(available==null || job!=null)return;
                job=new Job(available){Kind="c"};available=null;
                Send("get|"+job.Id);Notice("等待接收文件…");
            };
            dragCheck.Tick+=TrackDrag;
            timeout.Tick+=(s,e)=>{
                if(!peerKnown && (DateTime.UtcNow-lastHello).TotalSeconds>3)Hello();
                if(picking)return;
                var seconds=(DateTime.UtcNow-activity).TotalSeconds;
                if(job!=null && seconds>120)Abort("传输超时");
                else if(job==null && surface==null && seconds>(available==null?5:60)){available=null;Hide();}
            };
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        void Notice(string text){
            activity=DateTime.UtcNow;
            take.Visible=available!=null && job==null;
            label.Width=take.Visible?264:330;
            label.Text=text;
            var area=Screen.FromHandle(video).WorkingArea;
            Location=new Point(area.Right-Width-18,area.Bottom-Height-18);
            if(!Visible)Show();
        }
        void Send(string line){
            if(!alive)return;
            try{wire("x|"+line);}catch(IOException){Application.ExitThread();}
        }
        void Preferences(){
            enabled=LocalSecrets.Get("file-sharing")=="on";
            clipboard=LocalSecrets.Get("sync-clipboard")=="on";
            clipSequence=GetClipboardSequenceNumber();
            if(!clipboard){offered=null;available=null;}
            SyncDrag();
            if(job!=null)Abort("设置已更改");
        }
        string Flags(){return (enabled?"1":"0")+(clipboard?"1":"0");}
        internal async void Start(StreamReader reader){
            var hwnd=Handle;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Preferences();AddClipboardFormatListener(hwnd);timeout.Start();
            Hello();
            try{
                while(alive){
                    var line=await reader.ReadLineAsync();
                    if(line==null)break;
                    try{Receive(line);}catch(Exception){Abort("操作未完成，请检查目标文件夹和文件权限");}
                }
            }catch(IOException){}catch(ObjectDisposedException){}
            finally{alive=false;Application.ExitThread();}
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                alive=false;dragCheck.Dispose();timeout.Dispose();
                if(surface!=null)surface.Dispose();
                if(job!=null){job.Dispose();job=null;}
                if(IsHandleCreated)RemoveClipboardFormatListener(Handle);
            }
            base.Dispose(disposing);
        }
        static string NewId(){return Guid.NewGuid().ToString("N");}
        DateTime pendingMenu;
        void Mode(){
            if(Host || job!=null || picking)return;
            if(!peerKnown){pendingMenu=DateTime.UtcNow.AddSeconds(8);Hello();Notice("正在获取对方文件传输设置…");return;}
            if(surface!=null){surface.Close();return;}
            if(!enabled || !remoteEnabled){
                Send("hello|"+Flags());
                Notice(!enabled?"请在「此电脑」开启文件传输":"请在对方「此电脑」开启文件传输");return;
            }
            if(explicitPicker)ChooseTransfer();else ShowSurface(false);
        }
        void RequestRemote(string point,string dest){
            TransferArchive.CheckPath(dest);
            job=new Job(NewId()){Kind="f",Destination=dest};
            Send("pull|"+job.Id+"|"+point);Notice(point=="pick"?"请在远程画面中选择文件":"正在读取选中的远程文件…");
        }
        static FileStream Temp(){
            return new FileStream(Path.Combine(Path.GetTempPath(),"desklink-"+NewId()+".tmp"),FileMode.CreateNew,
                FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose|FileOptions.SequentialScan);
        }
        async void Pack(string id,string[] files,string kind,string point){
            var j=job=new Job(id){Sending=true,Kind=kind};
            Notice("正在准备文件…");
            try{
                var cancel=j.Cancel.Token;
                var data=await Task.Run(()=>{
                    var stream=Temp();
                    try{TransferArchive.Pack(files,stream,cancel);stream.Position=0;return stream;}
                    catch{stream.Dispose();throw;}
                });
                if(job!=j){data.Dispose();return;}
                j.Data=data;BeginSend(j,point);
            }catch(Exception){if(job==j)Abort("无法读取文件，暂不支持网络盘或链接");}
        }
        void BeginSend(Job j,string point){
            j.Size=j.Data.Length;
            Send("start|"+j.Id+"|"+j.Kind+"|"+j.Size+"|"+point);
            if(point=="pick")Notice("请在远程画面中选择保存目录");
            activity=DateTime.UtcNow;
        }
        void Abort(string reason){
            if(job!=null){Send("cancel|"+job.Id);job.Dispose();job=null;}
            if(reason!=null)Notice(reason);
        }
        void Progress(Job j){
            activity=DateTime.UtcNow;
            if(j.Kind=="f" || j.Kind=="c")
                Notice((j.Sending?"正在发送":"正在接收")+"  "+(j.Sent*100/j.Size)+"%    "+(j.Sent/1048576.0).ToString("0.0")+" / "+(j.Size/1048576.0).ToString("0.0")+" MB");
        }
        void Pump(Job j,long ack){
            if(!j.Sending || j.Data==null || ack<j.Ack || ack>j.Sent || j.Finished)return;
            j.Ack=ack;
            var buffer=new byte[12000];
            while(j.Sent-j.Ack<96000 && j.Sent<j.Size){
                int count=j.Data.Read(buffer,0,buffer.Length);
                if(count<=0)throw new IOException();
                j.Hash.TransformBlock(buffer,0,count,buffer,0);
                Send("data|"+j.Id+"|"+Convert.ToBase64String(buffer,0,count));
                j.Sent+=count;
            }
            Progress(j);
            if(j.Ack==j.Size){
                j.Hash.TransformFinalBlock(new byte[0],0,0);
                j.Finished=true;
                Send("end|"+j.Id+"|"+Convert.ToBase64String(j.Hash.Hash));
            }
        }
        void Receive(string line){
            if(line=="mode"){Mode();return;}
            if(line=="settings"){Preferences();Hello();return;}
            var p=line.Split('|');
            if(p.Length<3 || p[0]!="x")return;
            string op=p[1],id=p[2];
            if(op=="picker"){explicitPicker=true;return;}
            if(op=="hello" || op=="flags"){
                peerKnown=true;
                remoteEnabled=id.StartsWith("1");remoteClipboard=id.EndsWith("1");
                SyncDrag();
                if(pendingMenu>DateTime.UtcNow){pendingMenu=DateTime.MinValue;BeginInvoke(new Action(Mode));}
                if(op=="hello")Send("flags|"+Flags());
                Send("picker|1");
                return;
            }
            Guid valid;
            if(!Guid.TryParseExact(id,"N",out valid))return;
            if(op=="offer" && remoteClipboard && remoteEnabled && clipboard && enabled && job==null){
                available=id;Notice("对方复制了文件 · 接收后可按 Ctrl+V");return;
            }
            if(op=="pull" || op=="get"){
                if(job!=null || picking || !enabled){Send("cancel|"+id);return;}
                if(op=="get" && clipboard && offered!=null && offerId==id){
                    Pack(id,offered,"c","");offered=null;return;
                }
                if(op=="pull" && Host && remoteEnabled){
                    if(p[3]=="pick"){BeginInvoke(new Action(()=>PickSource(id)));return;}
                    try{
                        var files=ExplorerDrop.Resolve(ExplorerDrop.Unmap(Screen.PrimaryScreen.Bounds,p[3]),true);
                        Pack(id,files,"f","");return;
                    }catch(Exception){BeginInvoke(new Action(()=>PickSource(id)));return;}
                }
                Send("cancel|"+id);return;
            }
            if(op=="start"){
                if(job!=null && (job.Id!=id || job.Data!=null || job.Kind!=p[3] || job.Sending)){Send("cancel|"+id);return;}
                string kind=p[3];
                long size=long.Parse(p[4]);
                bool file=kind=="f" || kind=="c";
                if(size<=0 || (file?(!enabled || size>TransferArchive.Limit+16777216):
                    (!clipboard || (kind!="i" && kind!="t") || size>16777216)) ||
                    (kind=="c" && (!clipboard || job==null)) || (kind=="f" && !Host && job==null)){
                    Send("cancel|"+id);return;
                }
                if(job==null)job=new Job(id){Kind=kind};
                job.Size=size;activity=DateTime.UtcNow;
                if(kind=="f" && Host){
                    if(picking){Abort("请先完成当前文件选择");return;}
                    try{
                        if(p[5]!="pick"){
                            job.Destination=ExplorerDrop.Resolve(ExplorerDrop.Unmap(Screen.PrimaryScreen.Bounds,p[5]),false)[0];
                            TransferArchive.CheckPath(job.Destination);
                        }
                    }catch(Exception){job.Destination=null;}
                    if(job.Destination==null){
                        var waiting=job;
                        BeginInvoke(new Action(()=>PickDestination(waiting)));return;
                    }
                }
                if(kind=="c"){
                    job.Destination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Desklink 收件箱",id.Substring(0,8));
                    Directory.CreateDirectory(job.Destination);
                }
                StartReceiving(job,file);return;
            }
            var j=job;
            if(j==null || j.Id!=id)return;
            if(op=="cancel"){j.Dispose();job=null;Notice("未传输 · 已取消或无法识别拖放位置");return;}
            if(op=="ack"){Pump(j,long.Parse(p[3]));return;}
            if(op=="ok" && j.Sending && j.Finished){
                j.Dispose();job=null;
                if(j.Kind=="f" || j.Kind=="c")Notice("已发送 · 源文件保留");
                return;
            }
            if(j.Sending || j.Finished || j.Data==null)return;
            if(op=="data"){
                var bytes=Convert.FromBase64String(p[3]);
                if(bytes.Length==0 || bytes.Length>12000 || j.Sent+bytes.Length>j.Size)throw new IOException();
                j.Hash.TransformBlock(bytes,0,bytes.Length,bytes,0);
                j.Data.Write(bytes,0,bytes.Length);j.Sent+=bytes.Length;
                Progress(j);Send("ack|"+id+"|"+j.Sent);return;
            }
            if(op=="end"){
                j.Hash.TransformFinalBlock(new byte[0],0,0);
                if(j.Sent!=j.Size || p[3]!=Convert.ToBase64String(j.Hash.Hash))throw new IOException();
                j.Data.Position=0;j.Finished=true;Complete(j);
            }
        }

        async void Complete(Job j){
            try{
                if(j.Kind=="f" || j.Kind=="c"){
                    var cancel=j.Cancel.Token;
                    var paths=await Task.Run(()=>TransferArchive.Extract(j.Data,j.Destination,cancel));
                    if(j!=job)return;
                    if(j.Kind=="c"){
                        var list=new StringCollection();list.AddRange(paths);Clipboard.SetFileDropList(list);
                        clipSequence=GetClipboardSequenceNumber();
                        Notice("已存至文档中的 Desklink 收件箱 · Ctrl+V 粘贴");
                    }else Notice("已接收至 "+j.Destination);
                }else if(clipboard){
                    var data=((MemoryStream)j.Data).ToArray();
                    if(j.Kind=="t")Clipboard.SetText(Encoding.UTF8.GetString(data));
                    else{
                        if(data.Length<24 || data[0]!=137 || data[1]!=80 || data[2]!=78 || data[3]!=71)throw new InvalidDataException();
                        int w=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,16));
                        int h=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,20));
                        if(w<=0 || h<=0 || (long)w*h>16800000)throw new InvalidDataException();
                        using(var image=Image.FromStream(j.Data))Clipboard.SetImage(image);
                    }
                    clipSequence=GetClipboardSequenceNumber();
                }
                Send("ok|"+j.Id);j.Dispose();job=null;
            }catch(Exception){if(job==j)Abort("未完成接收，请检查空间和目录权限");}
        }
        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            if(m.Msg!=0x031D || !alive || !clipboard || !remoteClipboard)return;
            BeginInvoke(new Action(CopyNew));
        }
        void CopyNew(){
            uint sequence=GetClipboardSequenceNumber();
            if(!alive || job!=null || !clipboard || !remoteClipboard || clipSequence==sequence)return;
            clipSequence=sequence;
            try{
                offered=null;available=null;
                if(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") ||
                   Clipboard.ContainsData("CanIncludeInClipboardHistory") || Clipboard.ContainsData("Clipboard Viewer Ignore"))return;
                var id=NewId();
                if(Clipboard.ContainsFileDropList()){
                    if(!enabled || !remoteEnabled)return;
                    if(Clipboard.GetFileDropList().Count==0)return;
                    var paths=Clipboard.GetFileDropList();
                    offered=new string[paths.Count];paths.CopyTo(offered,0);offerId=id;
                    Send("offer|"+id);return;
                }
                byte[] bytes;
                string kind;
                if(Clipboard.ContainsImage()){
                    using(var image=Clipboard.GetImage())
                    using(var output=new MemoryStream()){
                        if(image==null || (long)image.Width*image.Height>16800000)return;
                        image.Save(output,ImageFormat.Png);
                        bytes=output.ToArray();kind="i";
                    }
                }else if(Clipboard.ContainsText()){
                    bytes=Encoding.UTF8.GetBytes(Clipboard.GetText());kind="t";
                }else return;
                if(bytes.Length==0 || bytes.Length>16777216)return;
                job=new Job(id){Sending=true,Data=new MemoryStream(bytes),Kind=kind};BeginSend(job,"");
            }catch(Exception){Abort("剪贴板暂时不可用");}
        }
    }
}
