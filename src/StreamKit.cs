using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DeskLink
{
    internal sealed class Profile
    {
        public readonly string Label, Resolution;
        public readonly int Fps, Kbps;
        public readonly bool Fast;
        internal bool Virtual,Follow,Hidden;
        internal Profile WithHidden(bool hidden){
            var p=(Profile)MemberwiseClone();p.Hidden=hidden;if(!hidden)p.Virtual=false;return p;
        }
        internal Profile WithVirtual(bool enabled){
            var p=(Profile)MemberwiseClone();p.Virtual=enabled;p.Hidden=enabled || Hidden;return p;
        }
        internal bool Covered {get{return Hidden && !Virtual;}}
        internal Profile WireProfile(){
            return new Profile(Label,Resolution,Fps,Kbps,Fast){Virtual=Virtual,Hidden=Hidden};
        }
        Profile(string label, string resolution, int fps, int kbps, bool fast)
        { Label = label; Resolution = resolution; Fps = fps; Kbps = kbps; Fast = fast; }
        public static readonly Profile[] All = {
            new Profile("异地均衡 · 1080p / 60 帧 / 12 Mbps", "1920x1080", 60, 12000, true),
            new Profile("网络不稳 · 720p / 60 帧 / 6 Mbps", "1280x720", 60, 6000, true),
            new Profile("精细桌面 · 1440p / 60 帧 / 20 Mbps", "2560x1440", 60, 20000, true),
            new Profile("高清办公 · 1440p / 30 帧 / 12 Mbps", "2560x1440", 30, 12000, true),
            new Profile("高刷新率 · 1080p / 120 帧 / 25 Mbps", "1920x1080", 120, 25000, true),
            new Profile("省带宽 · 720p / 30 帧 / 4 Mbps", "1280x720", 30, 4000, false)
        };
        public override string ToString() { return Label; }
        public string PreferenceKey {get{return (Virtual?"virtual-":(Hidden?"cover-":""))+(Follow?"auto":Resolution)+"@"+Fps.ToString(System.Globalization.CultureInfo.InvariantCulture);}}
        internal static readonly string[] Sizes={"auto","1280x720","1920x1080","2560x1440","3840x2160"};
        internal static readonly int[] Rates={30,60,90,120};
        internal static Profile Create(string size,int fps,bool virtualScreen,System.Drawing.Size monitor)
        {
            if(!Sizes.Contains(size) || !Rates.Contains(fps))throw new ArgumentException("不支持该串流参数。");
            bool follow=size=="auto";
            string res=follow?monitor.Width+"x"+monitor.Height:size;
            if(!virtualScreen && !follow){
                var found=All.FirstOrDefault(p=>p.Resolution==res && p.Fps==fps);
                if(found!=null)return found;
            }
            var dims=res.Split('x');
            double pixels=Double.Parse(dims[0])*Double.Parse(dims[1]);
            var table=new int[,]{{4,6,9,12},{6,12,18,25},{12,20,30,40},{25,45,65,80}};
            int tier=pixels<=921600?0:pixels<=2073600?1:pixels<=3686400?2:3;
            int rate=table[tier,Array.IndexOf(Rates,fps)];
            return new Profile((virtualScreen?"虚拟屏":"桌面")+" · "+res+" / "+fps+" 帧 / "+rate+" Mbps",res,fps,rate*1000,fps>30)
                {Virtual=virtualScreen,Follow=follow,Hidden=virtualScreen};
        }
        internal Profile ForScreen(System.Drawing.Size screen){
            return Follow?Create("auto",Fps,Virtual,screen).WithHidden(Hidden):this;
        }
        internal static Profile Restore(string saved,Profile fallback=null)
        {
            bool v=(saved??"").StartsWith("virtual-",StringComparison.Ordinal);
            bool shared=(saved??"").StartsWith("shared-",StringComparison.Ordinal);
            bool hidden=(saved??"").StartsWith("private-",StringComparison.Ordinal);
            // 0.3.8 used private- for an exclusive virtual screen and shared- for ordinary display.
            bool covered=(saved??"").StartsWith("cover-",StringComparison.Ordinal);
            var parts=(v || hidden?saved.Substring(8):shared?saved.Substring(7):covered?saved.Substring(6):saved??"").Split('@');
            int fps;
            if(parts.Length==2 && Sizes.Contains(parts[0]) && Int32.TryParse(parts[1],out fps) && Rates.Contains(fps))
                return Create(parts[0],fps,v || hidden,System.Windows.Forms.Screen.PrimaryScreen.Bounds.Size).WithHidden(v || hidden || covered);
            return fallback??All[0];
        }
        internal string RateKey(string preference)
        {
            return (preference??"stream-profile")+"-mbps-"+Resolution+"@"+Fps;
        }
        internal int Rate(string preference)
        {
            var saved=LocalSecrets.Get(RateKey(preference));
            if(saved==null && preference!=null)saved=LocalSecrets.Get(RateKey(null));
            int rate;
            return Int32.TryParse(saved,out rate) && rate>=1 && rate<=BitrateSlider.Maximum ? rate : Kbps/1000;
        }
        public string Arguments(string host, bool tunnel = false, bool compatible = false,int mbps=0)
        {
            host = ValidateHost(host);
            if(mbps<0 || mbps>BitrateSlider.Maximum)throw new ArgumentOutOfRangeException("mbps");
            return String.Format("stream {0} "+(Virtual?"\"Virtual Display\"":"Desktop")+" --resolution {1} --fps {2} --bitrate {3} " +
                "--display-mode windowed {7} --absolute-mouse {4} " +
                (Virtual?"--quit-after":"--no-quit-after")+" --no-performance-overlay {5}{6}",
                host, Resolution, Fps, mbps==0?Kbps:mbps*1000, Resolution=="2560x1440"?"--no-game-optimization":"--game-optimization",
                Fast ? "--no-frame-pacing --no-vsync" : "--frame-pacing --vsync",
                tunnel ? " --packet-size 1120" : "",
                compatible ? "--video-codec H.264 --video-decoder software" : "--video-codec auto --video-decoder auto");
        }
        public static string ValidateHost(string value)
        {
            string host = (value ?? "").Trim();
            if (host.Length > 253 || !Regex.IsMatch(host, @"^[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?$")
                || Uri.CheckHostName(host) == UriHostNameType.Unknown)
                throw new ArgumentException("请输入被控电脑的 IPv4 地址或 DNS 主机名。");
            return host;
        }
    }

    internal static class Kit
    {
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public const string Archive = "MoonlightPortable-x64-6.2.0.zip";
        public const string ClientHash = "6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf";
        public const string Setup = "Apollo-0.4.6.exe";
        public const string SetupHash = "42b2aefaacb3474511517a56b96ee9f0517f30ac38b5dd2fda9fd5b478f5021a";
        public static void Verify(string path, string hash)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                if (!String.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), hash,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("文件校验失败，请重新解压完整软件包。");
            }
        }
        public static string Client(long uid)
        {
            if (!Startup.Installed) throw new InvalidOperationException("请先完成 Desklink 的首次安装。");
            string folder=ProfileFolder(uid);
            Directory.CreateDirectory(folder);
            string marker=Path.Combine(folder,"portable.dat");
            if(!File.Exists(marker))using(File.Create(marker)){}
            return Path.Combine(Root,"Moonlight-6.2.0","Moonlight.exe");
        }
        public static string ProfileFolder(long uid)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DoveDesk",uid>0?"uid-"+uid:"guest","Moonlight-6.2.0");
        }
        public static void InstallMoonlight()
        {
            string folder=Path.Combine(Startup.DirectoryPath,"Moonlight-6.2.0");
            string exe=Path.Combine(folder,"Moonlight.exe");
            if(File.Exists(exe))return;
            Directory.CreateDirectory(Startup.DirectoryPath);
            string archive = Path.Combine(Startup.DirectoryPath, Archive);
            Verify(archive, ClientHash);
            string temp = Path.Combine(Startup.DirectoryPath, Guid.NewGuid().ToString("N"));
            try
            {
                ZipFile.ExtractToDirectory(archive, temp);
                if (!File.Exists(Path.Combine(temp, "Moonlight.exe"))) throw new InvalidDataException("缺少控制端。");
                try { Directory.Move(temp, folder); }
                catch (IOException) { if (!File.Exists(exe)) throw; }
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        }
        public static Process Launch(string exe, string args, string workingDirectory = null)
        {
            return Process.Start(new ProcessStartInfo(exe, args) {
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(exe), UseShellExecute = false });
        }
    }
}
