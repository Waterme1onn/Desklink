using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        readonly FlowLayoutPanel streamPage=Stack();
        void BuildDirect()
        {
            direct.Controls.Add(Caption("远程协助",25,true));
            BuildAssist();
            const int inset=21, innerWidth=624, cardWidth=667, buttonWidth=118, gutter=12;
            const int fieldTop=80, fieldHeight=65;
            var connection=new DeskCard {Width=cardWidth,Height=166,Margin=new Padding(0,0,0,14)};
            connection.Controls.Add(DeskDialog.Copy("通过地址连接",inset,18,innerWidth,24,12,true));
            connection.Controls.Add(DeskDialog.Copy("填写对方电脑的局域网 IPv4 地址。异地时请用设备 ID 和临时码，或从「我的设备」连接。",inset,46,innerWidth,20,9,false));
            addressField.Location=new Point(inset,fieldTop);
            addressField.Width=innerWidth-gutter-buttonWidth;
            var connect=(DeskButton)Button("连接桌面",()=>StartClient(null));
            connect.Primary=true;connect.Size=new Size(buttonWidth,43);
            connect.Location=new Point(inset+innerWidth-buttonWidth,fieldTop+fieldHeight-43);
            address.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;connect.PerformClick();}};
            connection.Controls.AddRange(new Control[]{addressField,connect});
            var advanced=Button("局域网连接  ﹀",()=>{connection.Visible=lanCard.Visible=!lanCard.Visible;return Task.FromResult(0);});
            advanced.Width=162;
            direct.Controls.Add(advanced);
            direct.Controls.Add(connection);
            BuildLan();
            connection.Visible=lanCard.Visible=false;

            BuildQuality();
        }
        Task ShowHelp()
        {
            string file=Path.Combine(Kit.Root,"使用说明.txt");
            if(!File.Exists(file))file=Path.Combine(Kit.Root,"..","..","release","使用说明.txt");
            int height=Math.Min(686,Math.Max(480,Screen.FromControl(this).WorkingArea.Height-56));
            using(var dialog=new DeskDialog("使用说明","Windows 版  ·  "+Updates.Current,height,null,width:838)) {
                const string author="作者  ·  DOVER    ";
                const string domain="dove.best";
                var website=new LinkLabel {Text=author+domain,Location=new Point(573,36),Size=new Size(212,25),
                    Font=new Font("Microsoft YaHei UI",9.5f),ForeColor=Theme.Ink,TextAlign=ContentAlignment.MiddleLeft,
                    LinkArea=new LinkArea(author.Length,domain.Length),
                    LinkColor=Theme.AccentDark,ActiveLinkColor=Theme.Accent,LinkBehavior=LinkBehavior.HoverUnderline};
                website.LinkClicked+=(s,e)=>System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo("https://dove.best/"){UseShellExecute=true});
                dialog.Controls.Add(website);
                var guide=new GuideView(File.ReadAllText(file)) {Location=new Point(30,104),Size=new Size(778,height-186)};
                dialog.Controls.Add(guide);
                var done=DeskDialog.Action("完成",true);
                done.DialogResult=DialogResult.OK;dialog.Actions(done,false);
                dialog.ActiveControl=guide;
                dialog.ShowDialog(this);
            }
            return Task.FromResult(0);
        }
    }
}
