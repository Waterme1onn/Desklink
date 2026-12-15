using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeskLink
{
    internal static class LocalSecrets
    {
        static string FilePath(string name){
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DoveDesk","auth",name+".bin");
        }
        internal static string Get(string name)
        {
            try {
                string path=FilePath(name);
                return File.Exists(path) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser)) : null;
            } catch (IOException) {return null;} catch(CryptographicException){return null;}
        }
        internal static void Save(string name,string value)
        {
            string path=FilePath(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser);
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try {File.WriteAllBytes(temp,encrypted); if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);}
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
        internal static void Clear(string name) {File.Delete(FilePath(name));}
    }
}
