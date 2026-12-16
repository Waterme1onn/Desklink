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
            Bitmap wallpaper;
            internal void ReplaceCover(string data){
                var fresh=Wallpaper.Decode(data);if(fresh==null)return;
                var old=wallpaper;wallpaper=fresh;Invalidate();if(old!=null)old.Dispose();
            }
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
            internal Badge(){DoubleBuffered=true;}
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var bg=new SolidBrush(Color.FromArgb(27,35,55)))
                using(var shape=Theme.Rounded(ClientRectangle,12))g.FillPath(bg,shape);
                using(var brush=new SolidBrush(Dot))g.FillEllipse(brush,10,9,7,7);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(19,0,Width-20,Height),Color.White,TextFormatFlags.VerticalCenter);
            }
        }
        sealed class DeviceRow : DeskCard
        {
            internal long Owner;
            internal string Id;
            internal Action<Device,bool> RefreshState;
            internal DeviceCover Cover;
        }
        void UpdateCover(string key,string value)
        {
            foreach(var row in list.Controls.OfType<DeviceRow>())
                if("stream-profile-"+row.Owner+"-"+row.Id==key)row.Cover.ReplaceCover(value);
        }
        void BuildDeviceCards(Device[] items,long uid)
        {
            string pinKey="pinned-device-"+uid;
            string pinned=LocalSecrets.Get(pinKey);
            var sorted=items.OrderByDescending(d=>d.id==pinned).ToArray();
            var existing=list.Controls.OfType<DeviceRow>().Where(r=>r.Owner==uid).ToDictionary(r=>r.Id);
            bool changed=list.Controls.Count!=sorted.Length || sorted.Where((d,i)=>i>=list.Controls.Count ||
                !existing.ContainsKey(d.id) || list.Controls[i]!=existing[d.id]).Any();
            if(changed)list.SuspendLayout();
            try{
                if(changed){
                    foreach(Control child in list.Controls.Cast<Control>().ToArray()){
                        var row=child as DeviceRow;
                        if(row==null || row.Owner!=uid || !sorted.Any(d=>d.id==row.Id))child.Dispose();
                    }
                }
                for(int i=0;i<sorted.Length;i++){
                    DeviceRow row;
                    var device=sorted[i];
                    if(!existing.TryGetValue(device.id,out row)){
                        row=CreateRow(device,uid,pinKey);
                        list.Controls.Add(row);
                    }
                    if(changed && list.Controls[i]!=row)list.Controls.SetChildIndex(row,i);
                    row.RefreshState(device,device.id==pinned);
                }
            }finally{if(changed)list.ResumeLayout(true);}
        }
        DeviceRow CreateRow(Device device,long uid,string pinKey)
        {
            var row=new DeviceRow{Owner=uid,Id=device.id,Width=667,Height=276,Margin=new Padding(0,0,0,12)};
            var badge=new Badge{Location=new Point(17,16),Height=25,Font=new Font("Microsoft YaHei UI",9)};
            var name=DeskDialog.Copy("",86,13,401,31,13,true);
            name.UseMnemonic=false;name.AutoEllipsis=true;name.TextAlign=ContentAlignment.MiddleLeft;
            var ver=DeskDialog.Copy("",502,14,144,28,9,false);
            ver.TextAlign=ContentAlignment.MiddleRight;
            var cover=row.Cover=new DeviceCover(device.name??"",LocalSecrets.Get("cover-stream-profile-"+uid+"-"+device.id));
            cover.SetBounds(15,53,634,169);
            cover.Click+=async(s,e)=>await Busy(()=>ConnectDevice(device));
            row.Controls.AddRange(new Control[]{badge,name,ver,cover});
            bool top=false;
            string state="",version="";
            var buttons=new DeskButton[4];
            var lines=new Panel[4];
            Action<int,string,string,Func<Task>> add=(idx,label,glyph,run)=>{
                var btn=buttons[idx]=(DeskButton)Button(label,run);
                btn.Quiet=true;btn.Glyph=glyph;btn.CenterGroup=true;
                row.Controls.Add(btn);
                if(idx!=0)row.Controls.Add(lines[idx]=new Panel{Size=new Size(1,16),BackColor=Theme.Border});
            };
            add(0,"串流设置","\uE9E9",()=>DeviceQuality(device,uid));
            add(1,"置顶","\uE718",()=>{
                LocalSecrets.Save(pinKey,top?"":device.id);ShowDevices(deviceRows);bodyScroll.ScrollTo(0);
                return Task.FromResult(0);
            });
            add(2,"设备信息","\uE946",()=>DeviceDetails(device,uid,state,version));
            add(3,"更新","\uE895",()=>UpdateDevice(device));
            int previous=0;
            row.RefreshState=(current,pinned)=>{
                device=current;
                bool connected=online.Contains(device.id),signed=signedIn.Contains(device.id);
                var label=connected?"在线":signed?"已登录":signalUp?"离线":"同步中";
                if(state!=label){
                    state=label;badge.Text=state;badge.Width=state.Length==2?60:74;
                    badge.Dot=connected?Color.FromArgb(43,233,167):signed?Color.Gold:Color.Silver;
                    badge.Invalidate();name.Left=badge.Right+9;
                    cover.Text=connected?"进入桌面   →":signed?"未开启接入":signalUp?"设备离线":"同步中";
                }
                if(name.Text!=device.name){name.Text=device.name;cover.AccessibleName=device.name+" 进入桌面";}
                version=DeviceVersion(device.id);
                ver.Text=String.IsNullOrEmpty(version)?"":"v"+version;
                cover.Enabled=connected && user!=null && updateTarget!=device.id;
                if(top!=pinned){
                    top=pinned;buttons[1].Glyph=top?"\uE77A":"\uE718";buttons[1].Text=top?"取消置顶":"置顶";
                }
                int count=updateTarget==device.id || (connected && DeviceNeedsUpdate(version,publishedVersion))?4:3;
                buttons[3].Text=updateTarget==device.id?updateState:"更新";
                for(int i=0;i<4;i++)buttons[i].Enabled=user!=null && (i!=3 || updateTarget==null);
                if(previous==count)return;
                previous=count;
                int step=count==4?158:211;
                buttons[3].Visible=lines[3].Visible=count==4;
                for(int i=0;i<count;i++){
                    buttons[i].SetBounds(16+step*i+6,226,step-12,38);
                    if(i>0)lines[i].Location=new Point(16+step*i,237);
                }
            };
            return row;
        }
    }
}
