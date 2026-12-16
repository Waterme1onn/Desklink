using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal class SettingsRow : Button
    {
        readonly string glyph;
        readonly Color iconColor;
        string description;
        bool hover;
        internal SettingsRow(string title,string subtitle,string glyph,Color iconColor)
        {
            Text=title;AccessibleName=title;
            description=subtitle;this.glyph=glyph;this.iconColor=iconColor;
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
            Cursor=Cursors.Hand;Size=new Size(643,73);Margin=Padding.Empty;BackColor=Color.White;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
        }
        internal string Description {get{return description;}set{description=value;Invalidate();}}
        internal bool Separator {get;set;}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Width<96 || Height<40)return;
            if(hover || Focused&&ShowFocusCues){
                using(var path=Theme.Rounded(new Rectangle(2,2,Width-5,Height-5),11))
                using(var fill=new SolidBrush(Color.FromArgb(248,249,253)))g.FillPath(fill,path);
            }
            using(var icon=new Font("Segoe MDL2 Assets",14))
                TextRenderer.DrawText(g,glyph,icon,new Rectangle(15,0,37,Height),iconColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            using(var title=new Font("Microsoft YaHei UI",10.5f,FontStyle.Bold))
            using(var hint=new Font("Microsoft YaHei UI",9)) {
                TextRenderer.DrawText(g,Text,title,new Rectangle(65,14,Width-160,22),Theme.Ink,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g,description,hint,new Rectangle(65,39,Width-165,20),Theme.Quiet,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
            if(Separator)
                using(var line=new Pen(Color.FromArgb(236,237,244)))g.DrawLine(line,12,Height-1,Width-13,Height-1);
            DrawAccessory(g);
        }
        protected virtual void DrawAccessory(Graphics g)
        {
            int x=Width-25,y=Height/2;
            using(var line=new Pen(Theme.Quiet,1.5f))g.DrawLines(line,new[]{new Point(x-2,y-4),new Point(x+2,y),new Point(x-2,y+4)});
        }
    }
    internal sealed class AccessRow : SettingsRow
    {
        bool on;
        float position,from;
        System.Windows.Forms.Timer slide;
        int began;
        protected override void Dispose(bool disposing){
            if(disposing && slide!=null)slide.Dispose();
            base.Dispose(disposing);
        }
        void SetToggle(bool next){
            if(on==next)return;
            on=next;
            if(!Visible || !IsHandleCreated || !DeskDialog.Animations){
                if(slide!=null)slide.Stop();
                position=on?1:0;return;
            }
            if(slide==null){
                slide=new System.Windows.Forms.Timer{Interval=15};
                slide.Tick+=(s,e)=>{
                    float t=Math.Min(1f,unchecked(Environment.TickCount-began)/135f);
                    position=from+((on?1:0)-from)*(1-(1-t)*(1-t));
                    Invalidate(new Rectangle(Width-70,0,70,Height));
                    if(t>=1)slide.Stop();
                };
            }
            from=position;began=Environment.TickCount;slide.Start();
        }
        internal AccessRow(string title="自动接入",string glyph="\uE968"):base(title,string.Empty,glyph,Theme.Accent){}
        internal bool IsOn {
            get{return on;}
            set{SetToggle(value);AccessibleDescription=value?"已开启。按空格关闭。":"已关闭。按空格开启。";Invalidate();}
        }
        protected override void DrawAccessory(Graphics g)
        {
            var track=new Rectangle(Width-66,(Height-26)/2,46,26);
            DrawSwitch(g,track,on,position);
        }
        internal static void DrawSwitch(Graphics g,Rectangle track,bool on,float position=-1)
        {
            using(var background=new SolidBrush(on?Theme.Accent:Color.FromArgb(212,215,229)))
            using(var path=Theme.Rounded(track,13))g.FillPath(background,path);
            using(var shadow=new SolidBrush(Color.FromArgb(33,27,32,76))){
                int x=track.Left+3+(int)Math.Round(21*(position<0?(on?1:0):position));
                g.FillEllipse(shadow,x,track.Top+5,19,19);g.FillEllipse(Brushes.White,x,track.Top+3,19,19);
            }
        }
    }
    internal sealed partial class Desk
    {
        readonly AccessRow access=new AccessRow();
        readonly AccessRow autostart=new AccessRow("开机自启","\uE7E8");
        readonly AccessRow startInTray=new AccessRow("自启时收进托盘","\uE8BB");
        bool readingStartup;
        Label deviceCaption;
        internal Func<bool,Task> PreviewAccessChange {get;set;}
        bool? previewAccess;

        void BuildSettings()
        {
            local.Controls.Add(Caption("此电脑",25,true));
            deviceCaption=Caption(Environment.MachineName,10,false);
            deviceCaption.ForeColor=Theme.Quiet;deviceCaption.Margin=new Padding(2,0,0,12);local.Controls.Add(deviceCaption);
            local.Controls.Add(Caption("启动与后台",9,true));
            autostart.Enabled=false;
            autostart.Description="正在读取 Windows 启动设置…";
            autostart.Click+=async(s,e)=>await Busy(async()=>{
                bool enabled=!autostart.IsOn;
                autostart.Enabled=false;
                try {
                    await Task.Run(()=>Startup.SetAutostart(enabled));
                    status.Text=enabled?"已开启开机自启。":"已关闭开机自启。";
                } finally {autostart.Enabled=true;}
                await ReadStartupSetting();
            });
            startInTray.Description="Windows 登录后静默启动，可点击托盘图标打开。";
            startInTray.IsOn=LocalSecrets.Get("startup-tray")!="off";
            startInTray.Enabled=false;
            startInTray.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("startup-tray",startInTray.IsOn?"off":"on");
                startInTray.IsOn=!startInTray.IsOn;
                return Task.FromResult(0);
            });
            var closeToTray=new AccessRow("关闭窗口时留在托盘","\uE8A7") {
                Description="保持 Desklink 在后台运行，继续接收远程连接。",IsOn=CloseToTray};
            closeToTray.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("close-to-tray",closeToTray.IsOn?"off":"on");
                CloseToTray=!closeToTray.IsOn;
                closeToTray.IsOn=CloseToTray;
                return Task.FromResult(0);
            });
            SettingsGroup(autostart,startInTray,closeToTray);
            local.Controls.Add(Caption("接入",9,true));
            access.Click+=async(s,e)=>await Busy(async ()=>{
                if(PreviewAccessChange!=null){await PreviewAccessChange(!access.IsOn);ShowAccessPreview(!access.IsOn);return;}
                await SetAutoReceive(!access.IsOn);
            });
            var share=new AccessRow("共享壁纸缩略图","\uE91B"){IsOn=LocalSecrets.Get("share-cover")!="off",Description="同账号成功连接后分享系统壁纸缩略图，不包含窗口。关闭后停止发送。"};
            share.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("share-cover",share.IsOn?"off":"on");share.IsOn=!share.IsOn;
                return Task.FromResult(0);
            });
            var clipboard=new AccessRow("同步剪贴板","\uE8C8"){IsOn=LocalSecrets.Get("sync-clipboard")=="on",Description="仅限同账号会话。两端开启后同步新复制的文字、截图和文件邀请。"};
            clipboard.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("sync-clipboard",clipboard.IsOn?"off":"on");clipboard.IsOn=!clipboard.IsOn;
                if(exchange!=null)exchange.Pass("settings");
                return Task.FromResult(0);
            });
            var files=new AccessRow("文件传输","\uE8B7"){IsOn=LocalSecrets.Get("file-sharing")=="on",Description="双方开启后可直接拖放文件，或点悬浮条 ⇄ 选择文件。"};
            files.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("file-sharing",files.IsOn?"off":"on");files.IsOn=!files.IsOn;
                if(exchange!=null)exchange.Pass("settings");
                return Task.FromResult(0);
            });
            SettingsGroup(access,share,files,clipboard,
                Entry("绑定现有接入配置","已安装并设置 Apollo 的电脑可在这里登录本机组件。","\uE713",Theme.Quiet,ExistingHost));
            local.Controls.Add(Caption("设备管理",9,true));
            SettingsGroup(Entry("更新设备信息","修改设备名称和直接连接地址。","\uE70F",Color.FromArgb(49,121,152),Bind),
                Entry("从账号移除此电脑","从同账号的设备列表中移除。","\uE74D",Color.FromArgb(152,71,105),RemoveThisComputer));
            var stats=new AccessRow("性能统计","\uE9D9") {
                Description="下一次连接时默认展开画面角落的帧率统计。",IsOn=showStats};
            stats.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("stream-stats",showStats?"off":"on");
                showStats=!showStats;stats.IsOn=showStats;
                return Task.FromResult(0);
            });
            var audio=new AccessRow("播放远程声音","\uE767"){IsOn=playSound,Description="连接后播放对方电脑的声音。"};
            audio.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("stream-sound",playSound?"off":"on");
                audio.IsOn=playSound=!playSound;
                return Task.FromResult(0);
            });
            var decoder=new AccessRow("兼容解码","\uE7F4"){IsOn=LocalSecrets.Get("software-decode")=="on",Description="画面卡住时尝试 H.264 软件解码，会增加本机 CPU 占用。"};
            decoder.Click+=async(s,e)=>await Busy(()=>{
                LocalSecrets.Save("software-decode",decoder.IsOn?"off":"on");
                decoder.IsOn=!decoder.IsOn;
                return Task.FromResult(0);
            });
            RefreshStreamOptions=()=>{audio.IsOn=playSound;decoder.IsOn=LocalSecrets.Get("software-decode")=="on";};
            streamPage.Controls.Add(OptionsCard(stats,audio,decoder));
            RefreshAccessSurface();
        }
        async Task ReadStartupSetting()
        {
            if(readingStartup || IsDisposed)return;
            readingStartup=true;
            bool? enabled=null;
            try {
                if(Startup.Installed)enabled=await Task.Run(()=>Startup.Autostart());
            } catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
            finally {readingStartup=false;}
            if(IsDisposed)return;
            autostart.IsOn=enabled==true;
            autostart.Enabled=Startup.Installed;
            startInTray.Enabled=enabled==true;
            autostart.Description=!Startup.Installed?"安装后可修改 Windows 登录启动任务。":
                enabled.HasValue?"登录 Windows 后自动打开 Desklink。":"未检测到现有启动任务，开启可重新创建。";
        }
        SettingsRow Entry(string title,string hint,string glyph,Color color,Func<Task> run)
        {
            var item=new SettingsRow(title,hint,glyph,color);item.Click+=async(s,e)=>await Busy(run);return item;
        }
        void SettingsGroup(params SettingsRow[] rows)
        {
            local.Controls.Add(OptionsCard(rows));
        }
        Action RefreshStreamOptions;
        static DeskCard OptionsCard(params SettingsRow[] rows)
        {
            var card=new DeskCard {Width=667,Height=rows.Length*73+17,Margin=new Padding(0,0,0,8)};
            for(int i=0;i<rows.Length;i++){
                rows[i].Location=new Point(10,6+i*73);rows[i].Separator=i+1<rows.Length;card.Controls.Add(rows[i]);
            }
            return card;
        }
        internal void ShowAccessPreview(bool on){previewAccess=on;deviceCaption.Text="工作电脑";RefreshAccessSurface();}
        void RefreshAccessSurface()
        {
            bool enabled=previewAccess??(LocalSecrets.Get("receive")!="off");
            access.IsOn=enabled;
            access.Description=!enabled?"此电脑停止接入，仍可连接其他设备。":
                previewAccess.HasValue?"本机在线，已登录的同账号设备可连接。":
                user==null?"登录后自动上线，可接受同账号设备连接。":
                receive&&signalUp?"本机在线，已登录的同账号设备可连接。":
                "已开启，将在接入服务就绪后上线。";
            RefreshSession();
        }
        async Task SetAutoReceive(bool enable)
        {
            if (HasSession) throw new InvalidOperationException("请先结束当前连接。");
            try {
                if(enable) {
                    if(user!=null){
                        await Task.Run(()=>HostLifetime.Prepare());
                        if(LocalSecrets.Get("assist-cleanup")!=null){await RevokeInvites();LocalSecrets.Clear("assist-cleanup");}
                        await StartPeer(true);
                    }
                    LocalSecrets.Save("receive","on");
                    if(user==null)status.Text="自动接入已开启，登录后上线。";
                } else {
                    LocalSecrets.Save("receive","off");
                    if(receive)StopPeer();
                    await StopAccess();
                    if(user!=null && peer==null)await StartPeer(false);
                    status.Text="自动接入已关闭。";
                }
            } finally {RefreshAccessSurface();}
        }
        async Task RemoveThisComputer()
        {
            if(HasSession)throw new InvalidOperationException("请先结束当前连接。");
            if(user==null)throw new InvalidOperationException("请先登录 dove.best。");
            UpdateDeviceCatalog(await accounts.Devices(new {op="remove",id=LocalId()}));
            StopPeer();RefreshAccessSurface();
            await StopAccess();
            status.Text="已从设备列表移除此电脑。";
        }
    }
}
