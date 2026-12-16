using System;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        readonly DeskCard lanCard=new DeskCard {Width=667,Height=175};
        void BuildLan()
        {
            direct.Controls.Add(lanCard);
            lanCard.Controls.Add(DeskDialog.Copy("本机局域网地址",21,18,400,26,12,true));
            lanCard.Controls.Add(DeskDialog.Copy("把下方 IP 发给对方。仅首次通过 IP 连接时，需要在这里输入四位配对码。",21,48,624,23,9,false));
            var refresh=Button("刷新",()=>{RefreshLan();return Task.FromResult(0);});
            refresh.SetBounds(563,14,80,30);
            lanCard.Controls.Add(refresh);
            var pair=Button("输入四位配对码",EnterPin);
            pair.SetBounds(410,14,142,30);lanCard.Controls.Add(pair);
        }
        internal static bool LanAddress(byte[] b)
        {
            return b.Length==4 && (b[0]==10 || (b[0]==192 && b[1]==168) || (b[0]==172 && b[1]>=16 && b[1]<=31));
        }
        void RefreshLan()
        {
            while(lanCard.Controls.Count>4)lanCard.Controls[4].Dispose();
            int top=84;
            try{
                var ips=from n in NetworkInterface.GetAllNetworkInterfaces()
                    where n.OperationalStatus==OperationalStatus.Up &&
                        (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet || n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211) &&
                        !System.Text.RegularExpressions.Regex.IsMatch(n.Name+" "+n.Description,@"wintun|wireguard|clash|tailscale|zerotier|vpn|vmware|virtualbox|tap-windows|dovepeer|desklink|dovedesk|mihomo",System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                    let prop=n.GetIPProperties()
                    from a in prop.UnicastAddresses
                    where a.Address.AddressFamily==AddressFamily.InterNetwork && LanAddress(a.Address.GetAddressBytes())
                    orderby prop.GatewayAddresses.Count descending,n.Name
                    select new {Name=n.Name,IP=a.Address.ToString()};
                foreach(var row in ips.Distinct()){
                    string ip=row.IP;
                    lanCard.Controls.Add(DeskDialog.Copy(ip,21,top,215,30,14,true));
                    var label=DeskDialog.Copy(row.Name,246,top+5,258,24,10,false);
                    label.AutoEllipsis=true;lanCard.Controls.Add(label);
                    var copy=Button("复制地址",()=>{Clipboard.SetText(ip);status.Text="已复制 "+ip;return Task.FromResult(0);});
                    copy.SetBounds(525,top-2,118,36);
                    lanCard.Controls.Add(copy);top+=49;
                }
            }catch(NetworkInformationException){}
            if(top==84){lanCard.Controls.Add(DeskDialog.Copy("未找到可用的局域网地址。请检查 Wi-Fi 或网线，或通过「我的设备」连接。",21,top,625,32,10,false));top+=49;}
            lanCard.Height=top+12;
        }
    }
}
