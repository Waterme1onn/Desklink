using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        TaskCompletionSource<bool> pairCompletion;
        CancellationTokenSource hostPairing;
        string clientPairSession;

        static Process QuietMoonlight(string exe,string args,string folder,bool playSound=true)
        {
            var start=new ProcessStartInfo(exe,args) {
                CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=folder,
                WindowStyle=ProcessWindowStyle.Hidden,
                // Qt uses the current Windows display, even for CLI mode.
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            if(!playSound) {
                start.EnvironmentVariables["SDL_AUDIO_DRIVER"]="dummy";
                start.EnvironmentVariables["SDL_AUDIODRIVER"]="dummy";
            }
            return ComponentJob.Launch(start);
        }
        static void EndQuiet(Process process,bool closeRequested=false)
        {
            if(process.HasExited)return;
            if(!(closeRequested || process.CloseMainWindow()) || !process.WaitForExit(1200)) {
                try {process.Kill();process.WaitForExit(1000);} catch(InvalidOperationException){}
            }
        }
        static async Task<string> DesktopList(string exe,string ip,string folder)
        {
            using(var list=QuietMoonlight(exe,"list "+Profile.ValidateHost(ip),folder))
            using(var filter=new RemoteWindow.EngineWindowFilter(list)) {
                var names=list.StandardOutput.ReadToEndAsync();
                var errors=list.StandardError.ReadToEndAsync();
                if(!await Task.Run(()=>list.WaitForExit(8000))){
                    await Task.Run(()=>EndQuiet(list));
                    throw new TimeoutException("已直连，但 Apollo 未及时返回桌面列表。请检查对方的接入服务。");
                }
                await errors;
                return list.ExitCode==0?await names:"";
            }
        }
        internal static bool HasEntry(string names,string entry){
            return Array.Exists(names.Split('\n'),name=>String.Equals(name.Trim(),entry,StringComparison.OrdinalIgnoreCase));
        }
        internal static async Task<bool> CanStream(string exe,string ip,string folder,string entry="Desktop")
        {
            return HasEntry(await DesktopList(exe,ip,folder),entry);
        }
        async Task<bool> PairDirect(string exe,string ip,string folder)
        {
            string pin=ApolloPairing.RandomPin();
            using(var process=QuietMoonlight(exe,"pair "+ip+" --pin "+pin,folder))
            using(var filter=new RemoteWindow.EngineWindowFilter(process))
            using(var dialog=new DeskDialog("配对远程电脑","在对方的 Desklink 打开「远程协助 → 局域网连接 → 输入四位配对码」。",320,"\uE72E"))
            using(var check=new System.Windows.Forms.Timer {Interval=250}) {
                var output=process.StandardOutput.ReadToEndAsync();
                var errors=process.StandardError.ReadToEndAsync();
                dialog.Controls.Add(DeskDialog.Copy(pin,29,170,360,49,28,true));
                var cancel=DeskDialog.Action("取消配对",false);
                cancel.DialogResult=DialogResult.Cancel;dialog.Actions(cancel,false);
                var expiry=DateTime.UtcNow.AddSeconds(60);
                check.Tick+=(s,e)=>{
                    if(process.HasExited)dialog.DialogResult=process.ExitCode==0?DialogResult.OK:DialogResult.Abort;
                    else if(DateTime.UtcNow>expiry)dialog.DialogResult=DialogResult.Abort;
                };
                check.Start();
                var result=dialog.ShowDialog(this);
                check.Stop();
                await Task.Run(()=>EndQuiet(process));
                await Task.WhenAll(output,errors);
                if(result==DialogResult.Cancel)return false;
                if(result!=DialogResult.OK || !await CanStream(exe,ip,folder))
                    throw new InvalidOperationException("配对未完成。请检查对方的接入状态，再重试。");
                return true;
            }
        }
        async Task<string> PairIfNeeded(PeerEvent evt)
        {
            string ip=Profile.ValidateHost(evt.address);
            var connection=peer;
            int version=streamAttempt;
            long uid=assisting?0:user.uid;
            string folder=Kit.ProfileFolder(uid);
            string exe=await Task.Run(()=>Kit.Client(uid));
            if(peer!=connection || ending || version!=streamAttempt)return null;
            if(!assisting){
                if(deviceProfilePreference!=null && LocalSecrets.Get("stream-ok-"+deviceProfilePreference)==DesiredEntry())return null;
                var names=await DesktopList(exe,ip,folder);
                if(HasEntry(names,"Desktop") || HasEntry(names,"Virtual Display"))return names;
            }
            if(peer!=connection || ending || version!=streamAttempt)return null;
            status.Text="正在自动完成首次配对…";
            string pin=ApolloPairing.RandomPin();
            clientPairSession=evt.session;
            var complete=new TaskCompletionSource<bool>();
            pairCompletion=complete;
            using(var pair=QuietMoonlight(exe,"pair "+ip+" --pin "+pin,folder))
            using(var filter=new RemoteWindow.EngineWindowFilter(pair)) {
                var stdout=pair.StandardOutput.ReadToEndAsync();
                var stderr=pair.StandardError.ReadToEndAsync();
                Exception error=null;
                try {
                    connection.PairMessage("pair-pin",evt.session,pin);
                    Task<bool> reply=complete.Task;
                    if(await Task.WhenAny(reply,Task.Delay(25000))!=reply || !await reply)
                        throw new InvalidOperationException("对方未能完成自动配对，请在「此电脑」查看接入状态。");
                    await Task.Delay(600);
                } catch(Exception e){error=e;} finally {
                    if(pairCompletion==complete){pairCompletion=null;clientPairSession=null;}
                }
                await Task.Run(()=>EndQuiet(pair));
                await Task.WhenAll(stdout,stderr);
                if(error!=null)throw error;
            }
            var entries=await DesktopList(exe,ip,folder);
            if(!HasEntry(entries,"Desktop") && !HasEntry(entries,"Virtual Display"))throw new InvalidOperationException("配对后未找到桌面入口。");
            return entries;
        }
        async Task AnswerPair(PeerEvent evt)
        {
            if(!receive || hostPairing!=null)return;
            var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(23));
            hostPairing=lifetime;
            bool ok=false;
            try {
                using(var admin=await ApolloPairing.Open(lifetime.Token)) {
                    if(admin==null) throw new InvalidOperationException("已有 Apollo 管理账号。请保留现有配置，通过「配对管理」完成兼容设置。");
                    await admin.Complete(evt.detail,evt.session,lifetime.Token,assisting);
                    ok=true;
                }
            } catch(Exception e) {
                if(!lifetime.IsCancellationRequested)status.Text=e.GetBaseException().Message;
            } finally {
                try {
                    if(!lifetime.IsCancellationRequested && hostPairing==lifetime && peer!=null)
                        peer.PairMessage("pair-result",evt.session,ok?"ok":"error");
                } catch(IOException) {}
                if(hostPairing==lifetime)hostPairing=null;
                lifetime.Dispose();
            }
        }
    }
}
