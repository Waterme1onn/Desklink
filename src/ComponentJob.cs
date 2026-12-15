using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeskLink
{
    internal static class ComponentJob
    {
        static readonly object gate = new object();
        static SafeFileHandle job;
        static bool closed;

        public static Process Launch(ProcessStartInfo start)
        {
            var process = new Process { StartInfo = start };
            try { Start(process); return process; }
            catch { process.Dispose(); throw; }
        }

        public static void Start(Process process)
        {
            lock(gate)
            {
                if(closed)throw new InvalidOperationException("Desklink 正在退出。");
                if(job==null)job=Create();
                process.Start();
                if(AssignProcessToJobObject(job,process.Handle))return;
                int error=Marshal.GetLastWin32Error();
                if(process.HasExited)return;
                try { process.Kill(); process.WaitForExit(1000); }
                catch(InvalidOperationException) {}
                throw new Win32Exception(error);
            }
        }

        public static void Close()
        {
            lock(gate)
            {
                closed=true;
                if(job!=null){job.Dispose();job=null;}
            }
        }

        static SafeFileHandle Create()
        {
            const int extendedLimitInformation = 9;
            const uint killOnJobClose = 0x2000;
            var handle=CreateJobObject(IntPtr.Zero,null);
            if(handle.IsInvalid)throw new Win32Exception();
            var limits=new ExtendedLimits();
            limits.Basic.Flags=killOnJobClose;
            if(SetInformationJobObject(handle,extendedLimitInformation,ref limits,Marshal.SizeOf(limits)))return handle;
            int error=Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters
        {
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetInformationJobObject(SafeFileHandle handle,int type,ref ExtendedLimits limits,int length);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
    }
}
