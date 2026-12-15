using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Web.Script.Serialization;

namespace DeskLink
{
    internal sealed class PeerEvent
    {
        public System.Collections.Generic.Dictionary<string,string> versions { get; set; }
        public string kind { get; set; }
        public string address { get; set; }
        public string detail { get; set; }
        public string[] devices { get; set; }
        public string[] signedIn { get; set; }
        public string session { get; set; }
        public string from { get; set; }
        public int rttMs { get; set; }
        public int fps { get; set; }
        public int? videoKbps { get; set; }
        public string fromVersion { get; set; }
    }

    internal sealed class DirectPeer : IDisposable
    {
        readonly Process child;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public static bool Elevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        public DirectPeer(string id, string cookie, bool receive, Action<PeerEvent> update,string ticket=null,string assistId=null,string owner=null)
        {
            string exe = Path.Combine(Kit.Root,"DovePeer.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("软件包缺少直连组件，请完整解压。");
            child = new Process { StartInfo = new ProcessStartInfo(exe) {
                UseShellExecute = false, WorkingDirectory = Kit.Root, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8 } };
            child.OutputDataReceived += (s,e) => {
                if (e.Data == null) { update(new PeerEvent {kind="exited"}); return; }
                try { var evt = new JavaScriptSerializer().Deserialize<PeerEvent>(e.Data); if (evt != null) update(evt); }
                catch (ArgumentException) {}
            };
            try
            {
                ComponentJob.Start(child);
                child.BeginOutputReadLine();
                Send(new {Device=id,Cookie=cookie,Receive=receive,Version=Updates.Current.ToString(),Ticket=ticket,AssistID=assistId,Owner=owner});
            }
            catch { Dispose(); throw; }
        }
        void Send(object body)
        {
            child.StandardInput.WriteLine(json.Serialize(body));
            child.StandardInput.Flush();
        }
        public void Connect(string id) { Send(new {kind="connect",to=id}); }
        public void AcceptAssist() { Send(new {kind="assist-accept"}); }
        public void PreparingAssist() { Send(new {kind="assist-preparing"}); }
        public void UpdateStatus(string id,string detail) { Send(new {kind="update-status",to=id,detail=detail}); }
        public void Disconnect() { Send(new {kind="disconnect"}); }
        public void PairMessage(string type,string session,string value) {Send(new {kind=type,session=session,detail=value});}
        public void Dispose()
        {
            try {
                if (!child.HasExited) {
                    child.StandardInput.Close();
                    // Closing stdin gives the helper time to release its virtual interface.
                    if (!child.WaitForExit(1200)) child.Kill();
                }
            }
            catch (InvalidOperationException) {}
            catch (IOException) {}
            finally { child.Dispose(); }
        }
    }
}
