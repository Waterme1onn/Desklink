using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskLink
{
    internal sealed class HardwareInfo
    {
        internal string Cpu,Gpu,Ram,SystemName;
        [DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);
        static string Clean(string value)
        {
            return new string((value??"").Where(c=>!Char.IsControl(c)).Take(160).ToArray()).Trim();
        }
        internal static HardwareInfo Read()
        {
            var info=new HardwareInfo();
            try{
                info.Cpu=Clean(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","") as string);
            }catch(Exception){}
            try{
                var names=new List<string>();
                using(var query=new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController")){
                    query.Options.Timeout=TimeSpan.FromSeconds(4);
                    using(var adapters=query.Get()){
                        foreach(ManagementObject adapter in adapters)using(adapter){
                            string name=Clean(adapter["Name"] as string);
                            if(name.Length>0 && !name.StartsWith("Microsoft Remote",StringComparison.OrdinalIgnoreCase))names.Add(name);
                        }
                    }
                }
                info.Gpu=Clean(String.Join(" / ",names.Distinct()));
            }catch(Exception){}
            try{
                ulong kb;
                if(GetPhysicallyInstalledSystemMemory(out kb))info.Ram=(kb/1048576.0).ToString("0.#")+" GB";
            }catch(Exception){}
            var v=Environment.OSVersion.Version;
            info.SystemName=(v.Build>=22000?"Windows 11":v.Major==10?"Windows 10":"Windows")+"  ·  "+v.Build+
                (Environment.Is64BitOperatingSystem?"  ·  64 位":"  ·  32 位");
            return info;
        }
        internal string Encode()
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(String.Join("\n",new[]{Clean(Cpu),Clean(Gpu),Clean(Ram),Clean(SystemName)})));
        }
        internal static HardwareInfo Decode(string value)
        {
            if(String.IsNullOrEmpty(value)||value.Length>3072)return null;
            try{
                var fields=Encoding.UTF8.GetString(Convert.FromBase64String(value)).Split('\n');
                if(fields.Length!=4 || fields.Any(f=>f.Length>160 || f!=Clean(f)))return null;
                return new HardwareInfo{Cpu=fields[0],Gpu=fields[1],Ram=fields[2],SystemName=fields[3]};
            }catch(FormatException){return null;}
        }
    }
    internal sealed partial class Desk
    {
        HardwareInfo ownHardware;
        async void ShareHardware(string session)
        {
            var sender=peer;
            try{
                if(ownHardware==null)ownHardware=await Task.Run(()=>HardwareInfo.Read());
                if(!IsDisposed && !assisting && !ending && hostBusy && peerVideo && peerSession==session &&
                    user!=null && peer==sender && sender!=null)
                    sender.PairMessage("hardware",session,ownHardware.Encode());
            }catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
        }
        Task DeviceDetails(Device device,long uid,string state,string version)
        {
            string key="stream-profile-"+uid+"-"+device.id;
            var cached=(LocalSecrets.Get("hardware-"+key)??"").Split('|');
            var info=cached.Length==2?HardwareInfo.Decode(cached[1]):null;
            string stamp=info==null?"双方升级到 0.3.5 后，首次同账号远控时同步配置。":"上次同步  ·  "+cached[0];
            using(var dlg=HardwareDialog(device,state,version,Profile.Restore(LocalSecrets.Get(key),profile),info,stamp))
                dlg.ShowDialog(this);
            return Task.FromResult(0);
        }
        internal static DeskDialog HardwareDialog(Device device,string state,string version,Profile mode,HardwareInfo info,string stamp)
        {
            var dlg=new DeskDialog("设备信息",state+(String.IsNullOrEmpty(version)?"":"  ·  Desklink "+version),588,null,width:586);
            var name=DeskDialog.Copy(device.name,30,106,521,31,14,true);
            name.UseMnemonic=false;name.AutoEllipsis=true;dlg.Controls.Add(name);
            var card=new DeskCard{Location=new Point(27,148),Size=new Size(532,306)};
            dlg.Controls.Add(card);
            int top=9;
            Action<string,string,string,int> row=(icon,title,value,h)=>{
                var symbol=DeskDialog.Copy(icon,16,top+1,30,h-2,12,false);
                symbol.Font=new Font("Segoe MDL2 Assets",13);
                symbol.TextAlign=ContentAlignment.MiddleCenter;symbol.ForeColor=Theme.AccentDark;
                var key=DeskDialog.Copy(title,51,top+1,82,h-2,10,false);
                key.TextAlign=ContentAlignment.MiddleLeft;
                var data=DeskDialog.Copy(String.IsNullOrWhiteSpace(value)?"—":value,137,top+1,373,h-2,10,true);
                data.TextAlign=ContentAlignment.MiddleLeft;data.UseMnemonic=false;data.AutoEllipsis=true;
                card.Controls.AddRange(new Control[]{symbol,key,data});
                top+=h;
                if(top<285)card.Controls.Add(new Panel{BackColor=Theme.Border,Location=new Point(19,top),Size=new Size(489,1)});
            };
            row("\uE950","处理器",info==null?null:info.Cpu,52);
            row("\uE7F4","显卡",info==null?null:info.Gpu,62);
            row("\uE964","内存",info==null?null:info.Ram,43);
            row("\uE8A7","操作系统",info==null?null:info.SystemName,43);
            row("\uE774","绑定地址",String.IsNullOrWhiteSpace(device.address)?"未填写":device.address,43);
            row("\uE9E9","串流画质",(mode.Virtual?"虚拟屏  ·  ":mode.Covered?"原桌面遮罩  ·  ":"")+(mode.Follow?"跟随主控":mode.Resolution.Replace("x","×"))+"  ·  "+mode.Fps+" FPS",44);
            dlg.Controls.Add(DeskDialog.Copy(stamp,32,467,522,45,9,false));
            var done=DeskDialog.Action("完成",true);done.DialogResult=DialogResult.OK;dlg.Actions(done,false);
            return dlg;
        }
    }
}
