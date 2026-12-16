using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskLink
{
    // Windows CCD in legacy (non virtual-mode-aware) form. Never write the
    // temporary topology into the user's persistent display database.
    internal sealed class ExclusiveDisplay
    {
        [StructLayout(LayoutKind.Explicit,Size=72)]
        internal struct Route {
            [FieldOffset(0)] internal long Adapter;
            [FieldOffset(8)] internal uint Source;
            [FieldOffset(12)] internal uint SourceMode;
            [FieldOffset(20)] internal long TargetAdapter;
            [FieldOffset(28)] internal uint Target;
            [FieldOffset(32)] internal uint TargetMode;
        }
        [StructLayout(LayoutKind.Explicit,Size=64)]
        internal struct Mode {
            [FieldOffset(0)] internal uint Kind;
            [FieldOffset(16)] internal uint Width;
            [FieldOffset(20)] internal uint Height;
            [FieldOffset(28)] internal int X;
            [FieldOffset(32)] internal int Y;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode,Pack=4)]
        struct SourceName {
            public uint Type,Size;
            public long Adapter;
            public uint Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct AdapterInfo {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
        }
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint routes,out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint count,[Out] Route[] routes,ref uint n,[Out] Mode[] modes,IntPtr topology);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint count,[In] Route[] routes,uint n,[In] Mode[] modes,uint flags);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string name,uint index,ref AdapterInfo adapter,uint flags);

        internal Route[] Routes;
        internal Mode[] Modes;
        internal static ExclusiveDisplay Read(){
            uint paths,count;
            if(GetDisplayConfigBufferSizes(2,out paths,out count)!=0 || paths==0 || count==0)return null;
            var r=new Route[paths];var m=new Mode[count];
            if(QueryDisplayConfig(2,ref paths,r,ref count,m,IntPtr.Zero)!=0 || paths==0)return null;
            Array.Resize(ref r,(int)paths);Array.Resize(ref m,(int)count);
            if(r.Any(p=>p.SourceMode>=count || m[p.SourceMode].Kind!=1))return null;
            return new ExclusiveDisplay{Routes=r,Modes=m};
        }
        static bool IsApollo(Route path){
            var source=new SourceName{Type=1,Size=(uint)Marshal.SizeOf(typeof(SourceName)),Adapter=path.Adapter,Id=path.Source};
            if(DisplayConfigGetDeviceInfo(ref source)!=0)return false;
            for(uint i=0;i<128;i++){
                var info=new AdapterInfo{Size=Marshal.SizeOf(typeof(AdapterInfo))};
                if(!EnumDisplayDevices(null,i,ref info,0))break;
                if(!String.Equals(info.Name,source.Name,StringComparison.OrdinalIgnoreCase))continue;
                return String.Equals(info.Description,"SudoMaker Virtual Display Adapter",StringComparison.OrdinalIgnoreCase)
                    || (info.Id??"").IndexOf("SudoVDA",StringComparison.OrdinalIgnoreCase)>=0;
            }
            return false;
        }
        internal ExclusiveDisplay SelectRoutes(Func<Route,bool> include,bool origin){
            var selected=Routes.Where(include).ToArray();
            if(selected.Length==0)return null;
            var map=new Dictionary<uint,uint>();
            var used=new List<Mode>();
            Func<uint,uint> add=index=>{
                if(index==uint.MaxValue)return index;
                if(!map.ContainsKey(index)){
                    var mode=Modes[index];
                    if(origin && mode.Kind==1)mode.X=mode.Y=0;
                    map.Add(index,(uint)used.Count);used.Add(mode);
                }
                return map[index];
            };
            for(int i=0;i<selected.Length;i++){
                selected[i].SourceMode=add(selected[i].SourceMode);
                selected[i].TargetMode=add(selected[i].TargetMode);
            }
            return new ExclusiveDisplay{Routes=selected,Modes=used.ToArray()};
        }
        bool Apply(){
            const uint supplied=0x20,validate=0x40,apply=0x80,allowChanges=0x400;
            uint n=(uint)Routes.Length,m=(uint)Modes.Length;
            return SetDisplayConfig(n,Routes,m,Modes,supplied|validate|allowChanges)==0
                && SetDisplayConfig(n,Routes,m,Modes,supplied|apply|allowChanges)==0;
        }
        static bool SameTarget(Route a,Route b){return a.TargetAdapter==b.TargetAdapter && a.Target==b.Target;}
        bool Matches(ExclusiveDisplay expected){
            return Routes.Length==expected.Routes.Length && Routes.All(a=>expected.Routes.Any(b=>SameTarget(a,b)));
        }
        internal static bool OnlyApollo(){
            var current=Read();
            return current!=null && current.Routes.Length==1 && IsApollo(current.Routes[0]);
        }
        internal static ExclusiveDisplay Physical(){
            var current=Read();
            return current==null?null:current.SelectRoutes(p=>!IsApollo(p),false);
        }
        // Keep the encoder request separate from the virtual desktop. Let the
        // driver choose a compatible target timing without saving it to Windows.
        internal ExclusiveDisplay PreserveLayout(ExclusiveDisplay baseline){
            var primary=baseline.Routes.Select(p=>baseline.Modes[p.SourceMode]).FirstOrDefault(m=>m.X==0 && m.Y==0);
            var route=Routes.Single();
            var source=Modes[route.SourceMode];
            if(primary.Width<=source.Width || primary.Height<=source.Height ||
                (long)primary.Width*source.Height!=(long)primary.Height*source.Width)return null;
            source.Width=primary.Width;source.Height=primary.Height;
            route.SourceMode=0;route.TargetMode=uint.MaxValue;
            return new ExclusiveDisplay{Routes=new[]{route},Modes=new[]{source}};
        }
        internal bool Isolate(out bool attempted){
            attempted=false;
            var current=Read();
            if(current==null)return false;
            var only=current.SelectRoutes(IsApollo,true);
            if(only==null || only.Routes.Length!=1 || Routes.Any(p=>SameTarget(p,only.Routes[0])))return false;
            bool isolated=current.Routes.Length==1;
            // Refuse to change an unrelated monitor layout that changed during setup.
            if(!isolated && (current.Routes.Length!=Routes.Length+1 || Routes.Any(p=>!current.Routes.Any(q=>SameTarget(q,p)))))return false;
            attempted=true;
            var preferred=only.PreserveLayout(this);
            if(preferred!=null && preferred.Apply())return OnlyApollo();
            return (isolated || only.Apply()) && OnlyApollo();
        }
        internal bool Restore(){
            var current=Read();
            if(current!=null && current.Matches(this) && current.Routes.All(p=>{
                var old=Routes.First(q=>SameTarget(q,p));
                var a=current.Modes[p.SourceMode];var b=Modes[old.SourceMode];
                return a.X==b.X && a.Y==b.Y && a.Width==b.Width && a.Height==b.Height;
            }))return true;
            if(Apply())return true;
            // Hot unplugged hardware can invalidate the original paths.
            return SetDisplayConfig(0,null,0,null,0x80|0x0f)==0;
        }
    }

    // Runs in the existing Apollo lifetime guard, outside the UI job.
    internal sealed class DisplayLease:IDisposable
    {
        readonly EventWaitHandle prepare,pulse,release,active,armed;
        ExclusiveDisplay before;
        bool changed;
        long deadline;
        static EventWaitHandle Flag(string name,bool manual=false){
            return new EventWaitHandle(false,manual?EventResetMode.ManualReset:EventResetMode.AutoReset,name);
        }
        internal DisplayLease(string name){
            prepare=Flag(name+"-prepare");pulse=Flag(name+"-pulse");release=Flag(name+"-restore");
            active=Flag(name+"-exclusive",true);armed=Flag(name+"-armed",true);
        }
        internal bool Active{get{return active.WaitOne(0);}}
        internal bool Armed{get{return armed.WaitOne(0);}}
        internal void Prepare(){prepare.Set();}
        internal void Pulse(){pulse.Set();}
        internal void Release(){pulse.Reset();prepare.Reset();release.Set();}
        static long Now{get{return System.Diagnostics.Stopwatch.GetTimestamp()/System.Diagnostics.Stopwatch.Frequency;}}
        internal void Tick(){
            if(release.WaitOne(0) || (before!=null && Now>=deadline))Reset();
            if(prepare.WaitOne(0) && before==null){
                before=ExclusiveDisplay.Physical();
                if(before!=null){armed.Set();deadline=Now+75;}
            }
            if(!pulse.WaitOne(0) || before==null)return;
            if(!changed){
                if(!before.Isolate(out changed)){Reset();return;}
                active.Set();
            }else if(!ExclusiveDisplay.OnlyApollo()){Reset();return;}
            deadline=Now+8;
        }
        internal void Reset(){
            active.Reset();armed.Reset();
            if(changed && before!=null && !before.Restore()){deadline=0;return;}
            before=null;changed=false;
        }
        public void Dispose(){
            prepare.Dispose();pulse.Dispose();release.Dispose();active.Dispose();armed.Dispose();
        }
    }
}
