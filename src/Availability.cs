using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DeskLink
{
    internal static class Availability
    {
        const string Service = "ApolloService";
        const string Key = @"SYSTEM\CurrentControlSet\Services\ApolloService";
        public static string ApolloDirectory()
        {
            using(var key=Registry.LocalMachine.OpenSubKey(Key))
            {
                if(key==null)return null;
                string binary=Environment.ExpandEnvironmentVariables(Convert.ToString(key.GetValue("ImagePath")));
                var match=Regex.Match(binary,@"^""?(.+?\.exe)""?(?:\s|$)",RegexOptions.IgnoreCase);
                string path=match.Groups[1].Value;
                if(!match.Success || !Path.IsPathRooted(path))return null;
                string tools=Path.GetDirectoryName(path);
                return String.IsNullOrEmpty(tools)?null:Path.GetDirectoryName(tools);
            }
        }
        public static int Mode()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(Key))
                return key == null ? -1 : Convert.ToInt32(key.GetValue("Start", -1));
        }
        public static string Describe()
        {
            int mode = Mode();
            if (mode == -1) return "此电脑尚未启用接入";
            using (var service = new ServiceController(Service))
                return (service.Status == ServiceControllerStatus.Running ? "接入服务运行中" : "接入服务未就绪") +
                    (mode == 2 ? "   ·   已开机自启" : "   ·   未开机自启");
        }
        public static bool Running()
        {
            if (Mode() == -1) return false;
            using (var service = new ServiceController(Service)) return service.Status == ServiceControllerStatus.Running;
        }
        public static async Task Set(bool enable)
        {
            if (enable && Mode() == -1)
            {
                var path = Path.Combine(Kit.Root, Kit.Setup);
                await Task.Run(() => Kit.Verify(path, Kit.SetupHash));
                using (var setup = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }))
                    await Task.Run(() => setup.WaitForExit());
                if (Mode() == -1) throw new InvalidOperationException("未完成 Apollo 组件安装。");
            }
            var start = new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,
                enable ? "--enable-access" : "--disable-access") { UseShellExecute = true, Verb = "runas" };
            using (var helper = Process.Start(start))
            {
                await Task.Run(() => helper.WaitForExit());
                if (helper.ExitCode != 0) throw new InvalidOperationException("Windows 未完成服务变更，请检查系统服务状态。");
            }
        }
        public static int SetElevated(bool enable)
        {
            try
            {
                int mode=Mode();
                if (mode == -1) return enable?1:0;
                if (mode != 3)
                {
                    using (var change = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"),
                        "config ApolloService start= demand") { UseShellExecute = false, CreateNoWindow = true }))
                    { if(!change.WaitForExit(5000) || change.ExitCode!=0)return 2; }
                }
                using (var service = new ServiceController(Service))
                {
                    var target = enable ? ServiceControllerStatus.Running : ServiceControllerStatus.Stopped;
                    if(enable && service.Status==ServiceControllerStatus.StopPending)
                        service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(8));
                    if(!enable && service.Status==ServiceControllerStatus.StartPending)
                        service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(8));
                    if (enable && service.Status == ServiceControllerStatus.Stopped) service.Start();
                    if (!enable && service.Status != ServiceControllerStatus.Stopped && service.Status != ServiceControllerStatus.StopPending) service.Stop();
                    service.WaitForStatus(target, TimeSpan.FromSeconds(12));
                }
                return 0;
            }
            catch { return 3; }
        }
    }
}
