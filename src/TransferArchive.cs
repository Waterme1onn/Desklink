using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;

namespace DeskLink
{
    internal static class TransferArchive
    {
        internal const long Limit=8L*1024*1024*1024;
        const int MaxEntries=10000;
        internal static void CheckPath(string path){
            if(String.IsNullOrEmpty(path) || !Path.IsPathRooted(path) || path.StartsWith("\\") ||
                path.Length<3 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)throw new IOException();
            for(string p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p)){
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            }
        }
        static void Copy(Stream input,Stream output,ref long total,CancellationToken cancel){
            var buffer=new byte[65536];
            int count;
            while((count=input.Read(buffer,0,buffer.Length))>0){
                cancel.ThrowIfCancellationRequested();
                if((total+=count)>Limit)throw new IOException();
                output.Write(buffer,0,count);
            }
        }
        static void Add(ZipArchive archive,string file,string prefix,ref long size,ref int entries,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            if(++entries>MaxEntries)throw new IOException();
            CheckPath(file);
            string name=prefix+Path.GetFileName(file);
            if(String.IsNullOrEmpty(name) || name.Length>210 || name.Split('/').Length>32)throw new IOException();
            if(Directory.Exists(file)){
                archive.CreateEntry(name+"/");
                foreach(string child in Directory.EnumerateFileSystemEntries(file))Add(archive,child,name+"/",ref size,ref entries,cancel);
            }else{
                using(var input=File.OpenRead(file))
                using(var output=archive.CreateEntry(name,CompressionLevel.NoCompression).Open())Copy(input,output,ref size,cancel);
            }
        }
        internal static void Pack(string[] paths,Stream output,CancellationToken cancel){
            if(paths==null || paths.Length==0)throw new IOException();
            long size=0;int entries=0;
            using(var archive=new ZipArchive(output,ZipArchiveMode.Create,true)){
                foreach(var path in paths)Add(archive,path,"",ref size,ref entries,cancel);
            }
        }
        internal static string SafeName(string name){
            var parts=name.TrimEnd('/').Split('/');
            if(parts.Length>32 || name.Length>211)throw new InvalidDataException();
            foreach(var part in parts){
                if(part.Length==0 || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    Regex.IsMatch(part,@"^(?:con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                    throw new InvalidDataException();
            }
            return String.Join("\\",parts);
        }
        internal static string[] Extract(Stream input,string destination,CancellationToken cancel){
            CheckPath(destination);
            if(!Directory.Exists(destination))throw new DirectoryNotFoundException();
            string stage=Path.Combine(destination,".desklink-"+Guid.NewGuid().ToString("N"));
            var results=new List<string>();
            Directory.CreateDirectory(stage);
            try{
                long size=0;
                using(var archive=new ZipArchive(input,ZipArchiveMode.Read,true)){
                    if(archive.Entries.Count==0 || archive.Entries.Count>MaxEntries)throw new InvalidDataException();
                    foreach(var item in archive.Entries){
                        cancel.ThrowIfCancellationRequested();
                        string file=Path.Combine(stage,SafeName(item.FullName));
                        bool folder=item.FullName.EndsWith("/");
                        var parent=folder?file:Path.GetDirectoryName(file);
                        Directory.CreateDirectory(parent);
                        CheckPath(parent);
                        if(folder)continue;
                        if(item.Length>Limit-size)throw new InvalidDataException();
                        using(var source=item.Open())
                        using(var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write))Copy(source,target,ref size,cancel);
                        if(new FileInfo(file).Length!=item.Length)throw new InvalidDataException();
                        // Never auto-open a received file. Preserve Windows security prompts.
                        if(new DriveInfo(Path.GetPathRoot(file)).DriveFormat=="NTFS")MarkDownloaded(file);
                    }
                }
                cancel.ThrowIfCancellationRequested();
                foreach(var file in Directory.GetFileSystemEntries(stage)){
                    bool folder=Directory.Exists(file);
                    var name=Path.GetFileName(file);
                    var ext=folder?"":Path.GetExtension(name);
                    string target=Path.Combine(destination,name);
                    for(int i=2;File.Exists(target)||Directory.Exists(target);i++)
                        target=Path.Combine(destination,name.Substring(0,name.Length-ext.Length)+" ("+i+")"+ext);
                    if(folder)Directory.Move(file,target);else File.Move(file,target);
                    results.Add(target);
                }
                return results.ToArray();
            }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr attrs,uint create,uint flags,IntPtr template);
        static void MarkDownloaded(string file){
            using(var handle=CreateFile(file+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0,IntPtr.Zero)){
                if(handle.IsInvalid)throw new IOException();
                using(var writer=new StreamWriter(new FileStream(handle,FileAccess.Write)))writer.Write("[ZoneTransfer]\r\nZoneId=3\r\n");
            }
        }
    }
}
