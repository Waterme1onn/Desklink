using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        Exchange exchange;
        string exchangeFailed;
        void EndExchange(){
            if(exchange!=null){exchange.Dispose();exchange=null;}
        }
        void BeginExchange(){
            if(exchange!=null || peerSession==exchangeFailed || peer==null || !peerReady || ending || assisting || user==null ||
                peerSession==null || peerVersion==null || peerVersion<new Version(0,3,6) ||
                !(hostBusy?peerVideo:sessionWindow!=null && sessionWindow.Streaming))return;
            var session=peerSession;
            var channel=peer;
            var instance=new Exchange();
            exchange=instance;
            instance.Start(this,hostBusy?IntPtr.Zero:sessionWindow.DialogOwner.Handle,
                playback==null?"":playback.Wire.Resolution,
                line=>{
                    if(exchange!=instance || ending || assisting || peer!=channel || peerSession!=session)return;
                    if(line==null){
                        exchangeFailed=session;EndExchange();
                        status.Text="文件通道未就绪，请检查资源管理器后重连。";
                        return;
                    }
                    try{channel.PairMessage("exchange",session,line);}
                    catch(Exception){EndExchange();}
                });
        }
    }

    // Explorer launches the drag surface at the user's normal integrity level.
    // No elevated file operations, shell paths or commands come from the peer.
    internal sealed class Exchange:IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe,out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(IntPtr pipe,out int pid);
        [DllImport("kernel32.dll")] static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,int flags,System.Text.StringBuilder path,ref int size);
        static bool SameBinary(PipeStream stream,bool server){
            int pid;
            var handle=stream.SafePipeHandle.DangerousGetHandle();
            if(!(server?GetNamedPipeClientProcessId(handle,out pid):GetNamedPipeServerProcessId(handle,out pid)))return false;
            using(var p=OpenProcess(0x1000,false,pid)){
                int size=1024;
                var path=new System.Text.StringBuilder(size);
                return !p.IsInvalid && QueryFullProcessImageName(p,0,path,ref size) && String.Equals(path.ToString(),Application.ExecutablePath,StringComparison.OrdinalIgnoreCase);
            }
        }
        NamedPipeServerStream pipe;
        StreamWriter writer;
        bool closed,pendingMode;
        internal static dynamic Desktop(dynamic windows){
            int hwnd=0;
            object location=0,root=0;
            return windows.FindWindowSW(location,root,8,ref hwnd,1);
        }
        internal async void Start(Control owner,IntPtr video,string resolution,Action<string> send){
            try{
                var name="Desklink-"+Guid.NewGuid().ToString("N");
                var acl=new PipeSecurity();
                acl.SetAccessRuleProtection(true,false);
                acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.ReadWrite,AccessControlType.Allow));
                pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,262144,262144,acl);
                var ready=pipe.WaitForConnectionAsync();
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                Desktop(shell.Windows()).Document.Application.ShellExecute(Application.ExecutablePath,"--exchange "+name,"","open",1);
                if(await Task.WhenAny(ready,Task.Delay(8000))!=ready)throw new TimeoutException();
                await ready;
                if(closed || !SameBinary(pipe,true))throw new IOException();
                writer=new StreamWriter(pipe){AutoFlush=true};
                writer.WriteLine(video.ToInt64()+" "+resolution);
                if(pendingMode)Pass("mode");
                var reader=new StreamReader(pipe);
                while(!closed){
                    string line=await reader.ReadLineAsync();
                    if(line==null || line.Length>16384)break;
                    if(!closed)send(line);
                }
            }catch(Exception e){Debug.WriteLine(e.Message);}
            finally{if(!closed && !owner.IsDisposed)send(null);}
        }
        internal void Pass(string line){
            if(writer==null && !closed && line=="mode"){pendingMode=true;return;}
            if(writer!=null && !closed && line!=null && line.Length<=16384 && !line.Contains("\n") && !line.Contains("\r"))
                try{writer.WriteLine(line);}catch(IOException){Dispose();}
        }
        public void Dispose(){closed=true;if(pipe!=null)pipe.Dispose();}
        internal static int Run(string name){
            Guid id;
            if(DirectPeer.Elevated() || !name.StartsWith("Desklink-") || !Guid.TryParseExact(name.Substring(9),"N",out id))return 1;
            try{
                using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                    pipe.Connect(5000);
                    if(!SameBinary(pipe,false))return 2;
                    var reader=new StreamReader(pipe);
                    var setup=reader.ReadLine().Split(' ');
                    var writer=new StreamWriter(pipe){AutoFlush=true};
                    Application.EnableVisualStyles();
                    using(var ui=new ExchangePanel(new IntPtr(long.Parse(setup[0])),setup[1],s=>writer.WriteLine(s))){
                        ui.Start(reader);
                        Application.Run();
                    }
                }
                return 0;
            }catch(Exception e){Debug.WriteLine(e.Message);return 3;}
        }
    }
}
