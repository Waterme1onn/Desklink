using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        sealed class DeviceCover : Button
        {
            readonly Bitmap wallpaper;
            readonly int variant;
            bool hover;
            internal DeviceCover(string name,string value)
            {
                variant=(name.GetHashCode()&Int32.MaxValue)%3;
                wallpaper=Wallpaper.Decode(value);
                DoubleBuffered=true;FlatStyle=FlatStyle.Flat;
                SetStyle(ControlStyles.UserPaint|ControlStyles.Opaque,true);
                Cursor=Cursors.Hand;
            }
            protected override void Dispose(bool disposing){
                if(disposing && wallpaper!=null)wallpaper.Dispose();
                base.Dispose(disposing);
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Color.White);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var p=Theme.Rounded(ClientRectangle,12))g.SetClip(p);
                if(wallpaper!=null){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(wallpaper,ClientRectangle);
                }else{
                    var colors=new[]{Color.FromArgb(76,105,240),Color.FromArgb(133,73,223),Color.FromArgb(26,148,174)};
                    var baseColor=colors[variant];
                    using(var dark=new LinearGradientBrush(ClientRectangle,Color.FromArgb(13,23,61),baseColor,32f))g.FillRectangle(dark,ClientRectangle);
                    for(int j=0;j<4;j++){
                        var rect=new Rectangle(-140+j*115,-450+j*38,670,575);
                        using(var glow=new LinearGradientBrush(rect,Color.FromArgb(0,baseColor),Color.FromArgb(180,144,202,255),75f)){
                            glow.Blend=new Blend{Factors=new[]{0f,.04f,.26f,1f},Positions=new[]{0f,.75f,.94f,1f}};
                            g.FillEllipse(glow,rect);
                        }
                    }
                }
                using(var tint=new SolidBrush(Color.FromArgb(Enabled?(hover?28:58):120,8,13,38)))g.FillRectangle(tint,ClientRectangle);
                var pill=new Rectangle(Width/2-75,Height/2-22,150,44);
                using(var path=Theme.Rounded(pill,22))
                using(var bg=new SolidBrush(Enabled && (hover||Focused)?Theme.AccentDark:Color.FromArgb(157,19,27,49)))
                    g.FillPath(bg,path);
                using(var font=new Font("Microsoft YaHei UI",11,FontStyle.Bold))
                    TextRenderer.DrawText(g,Text,font,pill,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
        }
        sealed class Badge : Control
        {
            internal Color Dot;
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var bg=new SolidBrush(Color.FromArgb(27,35,55)))
                using(var shape=Theme.Rounded(ClientRectangle,12))g.FillPath(bg,shape);
                using(var brush=new SolidBrush(Dot))g.FillEllipse(brush,10,9,7,7);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(19,0,Width-20,Height),Color.White,TextFormatFlags.VerticalCenter);
            }
        }
        void BuildDeviceCards(Device[] items,string own,long uid)
        {
            string pinKey="pinned-device-"+uid;
            string pinned=LocalSecrets.Get(pinKey);
            if(user!=null && own!=null)LoadCover();
            foreach(var device in items.OrderByDescending(d=>d.id==pinned)){
                bool self=device.id==own,connected=online.Contains(device.id),top=device.id==pinned;
                bool onlineOnly=signedIn.Contains(device.id);
                string version=self?Updates.Current.ToString():DeviceVersion(device.id);
                string state=self?"本机":connected?"在线":onlineOnly?"已登录":signalUp?"离线":"同步中";
                string coverKey="cover-stream-profile-"+uid+"-"+device.id;
                var row=new DeskCard {Width=667,Height=276,Margin=new Padding(0,0,0,12)};
                var badge=new Badge {Text=state,Dot=self?Color.FromArgb(124,167,255):connected?Color.FromArgb(43,233,167):onlineOnly?Color.Gold:Color.Silver,
                    Location=new Point(17,16),Size=new Size(state.Length==2?60:74,25),Font=new Font("Microsoft YaHei UI",9)};
                var name=DeskDialog.Copy(device.name,badge.Right+9,13,401,31,13,true);
                name.UseMnemonic=false;name.AutoEllipsis=true;name.TextAlign=ContentAlignment.MiddleLeft;
                var ver=DeskDialog.Copy(String.IsNullOrEmpty(version)?"":"v"+version,502,14,144,28,9,false);
                ver.TextAlign=ContentAlignment.MiddleRight;
                var cover=new DeviceCover(device.name,self?localWallpaper:LocalSecrets.Get(coverKey)){
                    Text=self?"本机设置   →":connected?"进入桌面   →":onlineOnly?"未开启接入":signalUp?"设备离线":"同步中",
                    Enabled=self || (connected && user!=null && updateTarget!=device.id),
                    AccessibleName=device.name+(self?" 本机设置":" 进入桌面")};
                cover.SetBounds(15,53,634,169);
                cover.Click+=async(s,e)=>await Busy(()=>self?Page(1):ConnectDevice(device));
                row.Controls.AddRange(new Control[]{badge,name,ver,cover});
                bool updateVisible=!self && (updateTarget==device.id || (connected && DeviceNeedsUpdate(version,publishedVersion)));
                int step=updateVisible?158:211;
                Action<int,string,string,Func<Task>> action=(idx,label,glyph,run)=>{
                    var btn=(DeskButton)Button(label,run);
                    btn.Quiet=true;btn.Glyph=glyph;btn.Navigation=true;
                    btn.SetBounds(17+step*idx+(step-147)/2,226,147,38);
                    btn.Enabled=user!=null && (idx!=3 || updateTarget==null);
                    row.Controls.Add(btn);
                    if(idx>0)row.Controls.Add(new Panel {Location=new Point(16+step*idx,237),Size=new Size(1,16),BackColor=Theme.Border});
                };
                action(0,"串流设置","\uE9E9",()=>self?Page(3):DeviceQuality(device,uid));
                action(1,top?"取消置顶":"置顶",top?"\uE77A":"\uE718",()=>{
                    LocalSecrets.Save(pinKey,top?"":device.id);ShowDevices(deviceRows);bodyScroll.ScrollTo(0);
                    return Task.FromResult(0);
                });
                action(2,"设备信息","\uE946",()=>{
                    string info="状态   "+state+(String.IsNullOrEmpty(version)?"":"    ·    v"+version);
                    if(!String.IsNullOrEmpty(device.address))info+="\n绑定地址   "+device.address;
                    if(!self)info+="\n画质   "+Profile.Restore(LocalSecrets.Get("stream-profile-"+uid+"-"+device.id),profile).Label.Split('·')[0];
                    if(onlineOnly && !connected && !self)info+="\n请在对方电脑开启「此电脑 → 自动接入」。";
                    DeskDialog.Prompt(this,device.name,info,"完成",false);
                    return Task.FromResult(0);
                });
                if(updateVisible)action(3,updateTarget==device.id?updateState:"更新","\uE895",()=>UpdateDevice(device));
                list.Controls.Add(row);
            }
        }
    }
}
