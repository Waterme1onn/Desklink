using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace DeskLink
{
    internal static class HostLifetime
    {
        static readonly object gate = new object();
        static Process guard;
        static EventWaitHandle stop;
        internal static DisplayLease Display;
        static bool closing;

        public static bool Managed
        {
            get { lock(gate)return guard!=null && !guard.HasExited && !closing; }
        }

        public static void Prepare()
        {
            lock(gate)
            {
                if(closing)throw new InvalidOperationException("Desklink 正在退出。");
                if(!Managed)StartGuard();
            }
            Startup.InstallApollo();
            lock(gate)
            {
                if(!Managed)throw new InvalidOperationException("Desklink 接入组件已停止。");
                if(Availability.SetElevated(true)!=0)
                    throw new InvalidOperationException("Apollo 接入服务未能启动。");
            }
        }

        static void StartGuard()
        {
            if(guard!=null){guard.Dispose();guard=null;}
            if(stop!=null){stop.Dispose();stop=null;}
            string name=@"Local\Desklink-Apollo-"+Guid.NewGuid().ToString("N");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,name+"-ready"))
            using(var owner=Process.GetCurrentProcess())
            {
                var stopEvent=new EventWaitHandle(false,EventResetMode.ManualReset,name+"-stop");
                Process child=null;
                try
                {
                    string args=String.Format(CultureInfo.InvariantCulture,"--apollo-lifetime {0} {1} {2}",
                        owner.Id,owner.StartTime.ToUniversalTime().Ticks,name);
                    child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args) {
                        UseShellExecute=false,CreateNoWindow=true
                    });
                    if(!ready.WaitOne(5000) || child.HasExited)
                        throw new InvalidOperationException("未能接管 Apollo。请关闭其他 Windows 会话中的 Desklink 后再试。");
                    if(Display!=null)Display.Dispose();
                    Display=new DisplayLease(name);
                    guard=child;
                    stop=stopEvent;
                }
                catch
                {
                    stopEvent.Set();
                    stopEvent.Dispose();
                    if(child!=null)child.Dispose();
                    throw;
                }
            }
        }

        public static bool Stop(bool exiting=false)
        {
            lock(gate)
            {
                if(exiting)closing=true;
                if(guard==null)return true;
                stop.Set();
                var lease=Display;Display=null;
                if(lease!=null)lease.Dispose();
                if(!guard.WaitForExit(28000))return false;
                bool stopped=guard.ExitCode==0;
                guard.Dispose();
                stop.Dispose();
                guard=null;
                stop=null;
                return stopped || Availability.SetElevated(false)==0;
            }
        }

        public static int Watch(string pid,string start,string name)
        {
            int id;
            long ticks;
            Guid nonce;
            const string prefix=@"Local\Desklink-Apollo-";
            if(!Startup.Installed || !DirectPeer.Elevated() || !Int32.TryParse(pid,out id)
                || !Int64.TryParse(start,out ticks) || !name.StartsWith(prefix,StringComparison.Ordinal)
                || !Guid.TryParseExact(name.Substring(prefix.Length),"N",out nonce))return 1;
            try
            {
                using(var owner=Process.GetProcessById(id))
                using(var ready=EventWaitHandle.OpenExisting(name+"-ready"))
                using(var stopEvent=EventWaitHandle.OpenExisting(name+"-stop"))
                using(var display=new DisplayLease(name))
                using(var ownership=new Mutex(false,@"Global\Desklink-Apollo-Lifetime"))
                {
                    if(owner.StartTime.ToUniversalTime().Ticks!=ticks
                        || !String.Equals(owner.MainModule.FileName,Startup.InstalledExe,StringComparison.OrdinalIgnoreCase))return 1;
                    try { if(!ownership.WaitOne(3500))return 2; } catch(AbandonedMutexException) {}
                    try
                    {
                        if(owner.HasExited || stopEvent.WaitOne(0))return 1;
                        ready.Set();
                        int result=0;
                        try
                        {
                            while(!stopEvent.WaitOne(0) && !owner.WaitForExit(1000))
                            {
                                try {display.Tick();}catch(Exception){display.Reset();}
                                try { HideApolloTray(); }
                                catch(UnauthorizedAccessException) {}
                                catch(IOException) {}
                            }
                        }
                        finally {
                            try{display.Reset();}
                            finally{result=Availability.SetElevated(false);}
                        }
                        return result;
                    }
                    finally { ownership.ReleaseMutex(); }
                }
            }
            catch(ArgumentException) { return 1; }
            catch(InvalidOperationException) { return 1; }
            catch(Win32Exception) { return 1; }
            catch(UnauthorizedAccessException) { return 1; }
            catch(WaitHandleCannotBeOpenedException) { return 1; }
        }

        static void HideApolloTray()
        {
            IntPtr first=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"TRAY",null);
            if(first==IntPtr.Zero)return;
            string root=Availability.ApolloDirectory();
            if(root==null)return;
            string executable=Path.Combine(root,"sunshine.exe");
            // Apollo 0.4.6's pinned tray backend registers class TRAY with icon ID 0.
            for(IntPtr window=first;
                window!=IntPtr.Zero;window=FindWindowEx(IntPtr.Zero,window,"TRAY",null))
            {
                uint pid;
                GetWindowThreadProcessId(window,out pid);
                using(var process=OpenProcess(0x1000,false,pid))
                {
                    if(process.IsInvalid)continue;
                    var path=new StringBuilder(1024);
                    int length=path.Capacity;
                    if(!QueryFullProcessImageName(process,0,path,ref length)
                        || !String.Equals(path.ToString(),executable,StringComparison.OrdinalIgnoreCase))continue;
                }
                uint currentPid;
                GetWindowThreadProcessId(window,out currentPid);
                if(currentPid!=pid)continue;
                var icon=new NotifyIconData { Size=(uint)Marshal.SizeOf(typeof(NotifyIconData)),Window=window };
                Shell_NotifyIcon(2,ref icon);
            }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct NotifyIconData
        {
            public uint Size;
            public IntPtr Window;
            public uint Id, Flags, Callback;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
            public uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Info;
            public uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string InfoTitle;
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr Balloon;
        }

        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("kernel32.dll")]
        static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder path,ref int length);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern bool Shell_NotifyIcon(uint message,ref NotifyIconData data);
    }
}
