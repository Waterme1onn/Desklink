using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using Microsoft.Win32;

namespace DeskLink
{
    internal static class Startup
    {
        public static readonly string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Dove Desk");
        public static readonly string InstalledExe=Path.Combine(DirectoryPath,"DoveDesk.exe");
        public static bool Installed {get{return String.Equals(Application.ExecutablePath,InstalledExe,StringComparison.OrdinalIgnoreCase);}}
        static string Sid {get{using(var id=WindowsIdentity.GetCurrent())return id.User.Value;}}
        static string TaskName {get{return "DoveDesk-"+Sid;}}
        public static string Bell {get{return @"Local\DoveDesk-Show-"+Sid;}}

        public static bool ShowExisting()
        {
            EventWaitHandle bell;
            try {
                if(!EventWaitHandle.TryOpenExisting(Bell,System.Security.AccessControl.EventWaitHandleRights.Modify,out bell))return false;
                using(bell)return bell.Set();
            } catch(UnauthorizedAccessException) {return false;}
        }
        public static int OpenInstalled()
        {
            if (ShowExisting()) return 0;
            if (!File.Exists(InstalledExe)) return StartElevated(Application.ExecutablePath,"--install "+Sid);
            if (RunSystem("schtasks.exe","/Run /TN "+TaskName)==0) {
                for(int i=0;i<30;i++) {if(ShowExisting())return 0;Thread.Sleep(150);}
            }
            return StartElevated(InstalledExe,"");
        }
        static int StartElevated(string exe,string args)
        {
            try {
                using(var child=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=true,Verb="runas",
                    WorkingDirectory=Path.GetDirectoryName(exe)}))return 0;
            } catch(System.ComponentModel.Win32Exception e){return e.NativeErrorCode;}
        }
        static int RunSystem(string tool,string args)
        {
            using(var child=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,tool),args) {
                UseShellExecute=false,CreateNoWindow=true })) {
                if(!child.WaitForExit(30000))return 1;
                return child.ExitCode;
            }
        }
        public static void InstallApollo()
        {
            if(Availability.Mode()==-1) {
                // Apollo's official installer supersedes Sunshine's service.
                using(var legacy=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineSvc"))
                    if(legacy!=null)throw new InvalidOperationException("此电脑已有 Sunshine 服务。请先完成现有软件的切换，再开启 Desklink 接入。");
                string setup=Path.Combine(Kit.Root,Kit.Setup);
                Kit.Verify(setup,Kit.SetupHash);
                using(var child=ComponentJob.Launch(new ProcessStartInfo(setup,"/S"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Kit.Root})) {
                    if(!child.WaitForExit(180000) || child.ExitCode!=0)throw new InvalidOperationException("Apollo 接入组件安装未完成。");
                }
            }
        }
        public static int Install(string expectedSid)
        {
            try {
                if(!DirectPeer.Elevated() || expectedSid!=Sid)
                    throw new InvalidOperationException("需要由当前 Windows 用户批准管理员权限。");
                Directory.CreateDirectory(DirectoryPath);
                var files=new[]{"DovePeer.exe","wintun.dll",Kit.Archive,Kit.Setup,
                    "Wintun-LICENSE.txt","Third-party-NOTICES.txt","使用说明.txt"};
                foreach(string name in files)
                    File.Copy(Path.Combine(Kit.Root,name),Path.Combine(DirectoryPath,name),true);
                Kit.InstallMoonlight();
                RegisterTask();
                File.Copy(Application.ExecutablePath,InstalledExe,true);
                using(var main=Kit.Launch(InstalledExe,"")){}
                return 0;
            } catch(Exception e) {
                DeskDialog.Prompt(null,"安装未完成",e.GetBaseException().Message,"关闭",false);return 1;
            }
        }
        internal static bool? Autostart()
        {
            using(var child=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),
                "/Query /TN "+TaskName+" /XML") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})) {
                var output=child.StandardOutput.ReadToEndAsync();
                if(!child.WaitForExit(5000) || child.ExitCode!=0)return null;
                return AutostartFromTask(output.GetAwaiter().GetResult());
            }
        }
        internal static bool AutostartFromTask(string xml)
        {
            var task=new XmlDocument {XmlResolver=null};
            task.LoadXml(xml);
            var ns=new XmlNamespaceManager(task.NameTable);
            ns.AddNamespace("t","http://schemas.microsoft.com/windows/2004/02/mit/task");
            var enabled=task.SelectSingleNode("/t:Task/t:Settings/t:Enabled",ns);
            if(enabled!=null && (enabled.InnerText=="false" || enabled.InnerText=="0"))return false;
            return task.SelectSingleNode("/t:Task/t:Triggers/t:LogonTrigger[not(t:Enabled) or t:Enabled='true' or t:Enabled='1']",ns)!=null;
        }
        internal static void SetAutostart(bool enabled)
        {
            if(!Installed || !DirectPeer.Elevated())throw new InvalidOperationException("请在已安装的 Desklink 中修改开机自启。");
            RegisterTask(enabled);
            if(Autostart()!=enabled)throw new InvalidOperationException("Windows 未确认启动设置，请重新打开此页确认。");
        }
        static void RegisterTask(bool autoStart=true)
        {
            string xml=Path.Combine(DirectoryPath,"startup-"+Sid+"-"+Guid.NewGuid().ToString("N")+".xml");
            File.WriteAllText(xml,TaskXml(Sid,InstalledExe,autoStart),System.Text.Encoding.Unicode);
            try {
                if(RunSystem("schtasks.exe","/Create /TN "+TaskName+" /XML \""+xml+"\" /F")!=0)
                    throw new InvalidOperationException("无法创建 Desklink 的 Windows 登录启动任务。");
            } finally {File.Delete(xml);}
        }
        internal static string TaskXml(string sid,string exe,bool autoStart=true)
        {
            return @"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Triggers><LogonTrigger><Enabled>"+(autoStart?"true":"false")+@"</Enabled><UserId>"+sid+@"</UserId></LogonTrigger></Triggers>
  <Principals><Principal id=""Owner""><UserId>"+sid+@"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
  <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled></Settings>
  <Actions Context=""Owner""><Exec><Command>"+SecurityElement.Escape(exe)+@"</Command><Arguments>--background</Arguments></Exec></Actions>
</Task>";
        }
    }
}
