using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DeskLink
{
    internal sealed class ReleaseInfo
    {
        public string version { get; set; }
        public string sha256 { get; set; }
        public long bytes { get; set; }
        public string notes { get; set; }
    }
    internal static class Updates
    {
        public static readonly Version Current = new Version(0,3,6);
        static readonly Uri Origin = new Uri("https://dove.best/");
        const long Limit=24*1024*1024;
        static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DoveDesk","updates");
        static readonly HashSet<string> Files=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "DoveDesk.exe","DovePeer.exe","wintun.dll","Wintun-LICENSE.txt","Third-party-NOTICES.txt","使用说明.txt"
        };
        static HttpClient Client()
        {
            return new HttpClient(new HttpClientHandler{ AllowAutoRedirect=false }) { Timeout=TimeSpan.FromSeconds(35) };
        }
        public static async Task<ReleaseInfo> Check()
        {
            var release=await PublishedRelease().ConfigureAwait(false);
            return release!=null && new Version(release.version)>Current ? release : null;
        }
        internal static async Task<ReleaseInfo> PublishedRelease()
        {
            using(var http=Client())
            using(var response=await http.GetAsync(new Uri(Origin,"api/desk-release"),HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (response.StatusCode==System.Net.HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength.GetValueOrDefault()>4096) throw new InvalidDataException("更新清单无效。");
                byte[] buffer=new byte[4097];
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                {
                    int size=0, read;
                    while(size<buffer.Length && (read=await stream.ReadAsync(buffer,size,buffer.Length-size).ConfigureAwait(false))>0) size+=read;
                    if(size==buffer.Length) throw new InvalidDataException("更新清单过长。");
                    var item=new JavaScriptSerializer().Deserialize<ReleaseInfo>(System.Text.Encoding.UTF8.GetString(buffer,0,size));
                    Version version;
                    if(item==null || !Valid(item,out version)) throw new InvalidDataException("更新清单无效。");
                    return item;
                }
            }
        }
        static bool Valid(ReleaseInfo item,out Version version)
        {
            version=null;
            return Regex.IsMatch(item.version??"",@"^\d{1,5}\.\d{1,5}\.\d{1,5}$") &&
                Version.TryParse(item.version,out version) && Regex.IsMatch(item.sha256??"","^[0-9a-fA-F]{64}$") &&
                item.bytes>0 && item.bytes<Limit;
        }
        internal static string Notes(string name)
        {
            using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
                if(resource==null)return "";
                using(var reader=new StreamReader(resource))return reader.ReadToEnd().Trim();
            }
        }
        public static async Task<string> Download(ReleaseInfo info,IProgress<long> progress,CancellationToken cancellation)
        {
            Version version;
            if(!Valid(info,out version)||version<=Current) throw new InvalidDataException("更新版本无效。");
            string stage=Path.Combine(Cache,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            string archive=Path.Combine(stage,"update.zip");
            try {
                using(var http=Client())
                using(var response=await http.GetAsync(new Uri(Origin,"downloads/dovedesk/"+info.version+".zip"),HttpCompletionOption.ResponseHeadersRead,cancellation).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    using(var source=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var dest=File.Create(archive)) {
                        byte[] buffer=new byte[65536]; long total=0; int n,lastPercent=0;
                        while((n=await source.ReadAsync(buffer,0,buffer.Length,cancellation).ConfigureAwait(false))>0) {
                            total+=n;
                            if(total>info.bytes) throw new InvalidDataException("更新包大小不符。");
                            await dest.WriteAsync(buffer,0,n,cancellation).ConfigureAwait(false);
                            int percent=(int)(100*total/info.bytes);
                            if(progress!=null && percent>lastPercent){lastPercent=percent;progress.Report(total);}
                        }
                        if(total!=info.bytes) throw new InvalidDataException("更新包下载不完整。");
                    }
                }
                cancellation.ThrowIfCancellationRequested();
                Kit.Verify(archive,info.sha256);
                using(var zip=ZipFile.OpenRead(archive)) {
                    var names=zip.Entries.Select(e=>e.FullName).ToArray();
                    if(names.Any(name=>!Files.Contains(name)) || names.Length!=names.Distinct(StringComparer.OrdinalIgnoreCase).Count()
                        || !names.Contains("DoveDesk.exe") || !names.Contains("DovePeer.exe") || zip.Entries.Sum(e=>e.Length)>48*1024*1024)
                        throw new InvalidDataException("更新包文件列表无效。");
                }
                File.WriteAllText(Path.Combine(stage,"manifest.json"),new JavaScriptSerializer().Serialize(info));
                return stage;
            } catch { Directory.Delete(stage,true); throw; }
        }
        public static void Begin(string stage)
        {
            string runner=Path.Combine(stage,"UpdateRunner.exe");
            File.Copy(System.Windows.Forms.Application.ExecutablePath,runner,true);
            string install=Kit.Root.TrimEnd(Path.DirectorySeparatorChar);
            using(var current=Process.GetCurrentProcess())
                Process.Start(new ProcessStartInfo(runner,String.Format("--apply-update {0} \"{1}\" \"{2}\"",current.Id,install,stage)) {
                    UseShellExecute=false, WorkingDirectory=stage });
        }
        public static int Apply(string pid,string install,string stage)
        {
            bool restart=false;
            bool installed=false;
            try
            {
                int id;
                if(!String.Equals(install,Startup.DirectoryPath,StringComparison.OrdinalIgnoreCase) ||
                    !Int32.TryParse(pid,out id) || !String.Equals(Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath),stage,StringComparison.OrdinalIgnoreCase)
                    || !String.Equals(Path.GetDirectoryName(Path.GetFullPath(stage)),Cache,StringComparison.OrdinalIgnoreCase)) return 1;
                try {using(var process=Process.GetProcessById(id)) if(!process.WaitForExit(40000)) return 2;}
                catch(ArgumentException) {}
                restart=true;
                var info=new JavaScriptSerializer().Deserialize<ReleaseInfo>(File.ReadAllText(Path.Combine(stage,"manifest.json")));
                Version version;
                if(info==null || !Valid(info,out version) || version<=Current) return 3;
                var trusted=Check().GetAwaiter().GetResult();
                if(trusted==null || !String.Equals(info.sha256,trusted.sha256,StringComparison.OrdinalIgnoreCase)
                    || info.version!=trusted.version || info.bytes!=trusted.bytes) return 3;
                Replace(install,Path.Combine(stage,"update.zip"),info.sha256);
                installed=true;
                return 0;
            }
            catch(Exception e) {
                Debug.WriteLine(e.Message);return 4;
            }
            finally {
                if(restart) {
                    try {using(var child=Kit.Launch(Startup.InstalledExe,installed?"":"--update-failed")) {}}
                    catch(Exception error){DeskDialog.Prompt(null,"无法重新打开 Desklink",error.Message,"关闭",false);}
                }
            }
        }
        internal static void Replace(string install,string archive,string hash)
        {
            // Stage files on the destination volume. Restore any replaced files on errors.
            Kit.Verify(archive,hash);
            string transaction=Path.Combine(install,".update-"+Guid.NewGuid().ToString("N"));
            string newer=Path.Combine(transaction,"new"), older=Path.Combine(transaction,"old");
            Directory.CreateDirectory(newer); Directory.CreateDirectory(older);
            var replaced=new List<string>();
            bool keepBackup=false;
            try {
                using(var zip=ZipFile.OpenRead(archive))
                    foreach(var e in zip.Entries) {
                        if(!Files.Contains(e.FullName)) throw new InvalidDataException("更新包含未知文件。");
                        e.ExtractToFile(Path.Combine(newer,e.FullName));
                    }
                foreach(string next in Directory.GetFiles(newer).OrderBy(f=>Path.GetFileName(f)=="DoveDesk.exe")) {
                    string name=Path.GetFileName(next);
                    string target=Path.Combine(install,name), backup=Path.Combine(older,name);
                    if(File.Exists(target)) File.Replace(next,target,backup);
                    else File.Move(next,target);
                    replaced.Add(name);
                }
            } catch {
                foreach(string name in replaced.AsEnumerable().Reverse()) {
                    try {
                        string target=Path.Combine(install,name), backup=Path.Combine(older,name);
                        if(File.Exists(backup)) File.Replace(backup,target,null);
                        else File.Delete(target);
                    } catch(IOException) {keepBackup=true;} catch(UnauthorizedAccessException) {keepBackup=true;}
                }
                throw;
            } finally { if(!keepBackup) {try{Directory.Delete(transaction,true);}catch(IOException){}} }
        }
    }
}
