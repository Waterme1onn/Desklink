using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        static readonly Color Pine = Theme.Accent;
        static readonly Color Surface = Theme.Canvas;
        readonly FlowLayoutPanel list = Stack(), devices = Stack(), local = Stack(), direct = Stack();
        Control refreshLine;
        Button[] tabs;
        sealed class MonitorMark : Control
        {
            public MonitorMark() { Size = new Size(44,44); BackColor = Color.White; }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.Clear(Parent.BackColor);
                using(var path=Theme.Rounded(new Rectangle(1,1,41,41),12))
                using(var fill=new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,Theme.BlueTint,Color.FromArgb(248,248,255),48f)) e.Graphics.FillPath(fill,path);
                using (var pen = new Pen(Pine,1.7f)) {
                    e.Graphics.DrawRectangle(pen,11,12,21,14); e.Graphics.DrawLine(pen,21,26,21,30);
                    e.Graphics.DrawLine(pen,16,31,26,31);
                }
            }
        }
        static FlowLayoutPanel Stack()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        }
        static Label Caption(string text, float size, bool bold)
        {
            return new Label { Text = text, AutoSize = true, Font = new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(0,8,8,12), ForeColor = Theme.Ink };
        }
        static FlowLayoutPanel Line(params Control[] children)
        {
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0,6,0,12) };
            line.Controls.AddRange(children); return line;
        }
        void BuildWindow()
        {
            Text = "Desklink"; Font = new Font("Microsoft YaHei UI",10); AutoScaleMode = AutoScaleMode.Dpi;
            Icon=Brand.Icon(32);
            BackColor = Surface; ClientSize = new Size(970,700); MinimumSize = new Size(922,575);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.None;
            Shown+=(s,e)=>new WindowShadow(this).Attach();
            Padding=new Padding(1);
            var outer = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=1, Margin=Padding.Empty };
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,192)); outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var rail = new Panel { Dock=DockStyle.Fill, Margin=Padding.Empty, BackColor=Theme.Rail };
            var brand = Caption("Desklink",15,true); brand.Location = new Point(67,32); rail.Controls.Add(brand);
            {
                var bitmap=Brand.Mark();
                var mark=new PictureBox{Left=15,Top=22,Size=new Size(46,46),SizeMode=PictureBoxSizeMode.Zoom,Image=bitmap};
                mark.Disposed+=(s,e)=>bitmap.Dispose();
                rail.Controls.Add(mark);
            }
            var main = new TableLayoutPanel { Dock=DockStyle.Fill, Margin=Padding.Empty, RowCount=3, ColumnCount=1 };
            footerRow=new RowStyle(SizeType.Absolute);
            main.RowStyles.Add(new RowStyle(SizeType.Absolute,53)); main.RowStyles.Add(new RowStyle(SizeType.Percent,100)); main.RowStyles.Add(footerRow);
            var bar = new Panel { Dock = DockStyle.Fill, Margin=Padding.Empty, Width=778, BackColor = Surface };
            EnableDrag(bar); EnableDrag(rail); EnableDrag(brand);
            var windowActions=new FlowLayoutPanel {Width=115,Height=34,WrapContents=false,Padding=Padding.Empty,Margin=Padding.Empty,BackColor=Surface};
            foreach (string item in new[]{"–","□","×"}) {
                var command=new DeskButton {Text=item,Size=new Size(36,30),Quiet=true,Margin=new Padding(0),Font=new Font("Segoe UI",12)};
                command.AccessibleName=item=="×"?"收进通知区域":item=="–"?"最小化":"最大化";
                command.Click+=(s,e)=>{
                    if(item=="×") Close();
                    else if(item=="–") WindowState=FormWindowState.Minimized;
                    else ToggleMaximized();
                };
                windowActions.Controls.Add(command);
            }
            bar.Controls.Add(windowActions);
            account.Text = "登录"; account.Size=new Size(164,36);account.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            account.Location = new Point(610,10); account.Click += async (s,e) => await Busy(Account); bar.Controls.Add(account);
            pageNotice=new Label {Left=33,Top=12,Height=29,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Quiet};
            bar.Controls.Add(pageNotice);
            bar.SizeChanged += (s,e) => { windowActions.Location=new Point(bar.ClientSize.Width-126,11); account.Left=bar.ClientSize.Width-account.Width-137; };
            bar.SizeChanged += (s,e)=>pageNotice.Width=Math.Max(0,bar.ClientSize.Width-account.Width-185);
            account.SizeChanged += (s,e) => account.Left=bar.ClientSize.Width-account.Width-137;
            var foot = BuildFooter();
            var help = Button("使用说明", ShowHelp);
            updateButton=Button("检查更新",CheckForUpdate);
            var update=updateButton;
            ((DeskButton)update).Navigation=true; ((DeskButton)update).Glyph="\uE72C";
            ((DeskButton)help).Navigation=true; ((DeskButton)help).Glyph="\uE82D";
            foreach(var item in new[]{update,help}){
                item.Size=new Size(162,38);item.Left=20;item.Anchor=AnchorStyles.Bottom|AnchorStyles.Left;rail.Controls.Add(item);
            }
            rail.Resize += (s,e) => {help.Top=rail.ClientSize.Height-53;update.Top=help.Top-44;};
            main.Controls.Add(bar,0,0); main.Controls.Add(bodyScroll,0,1); main.Controls.Add(foot,0,2);
            outer.Controls.Add(rail,0,0); outer.Controls.Add(main,1,0); Controls.Add(outer);
            body.Padding = new Padding(32,2,12,12);
            bodyScroll.Mount(body);
            tabs = new[] { Button("我的设备", () => Page(0)), Button("此电脑", () => Page(1)), Button("直接连接", () => Page(2)) };
            var glyphs=new[]{"\uE8A7","\uE7F4","\uE71B"};
            for (int i=0;i<tabs.Length;i++) {
                var tab=tabs[i]; tab.AutoSize=false; tab.Size=new Size(162,42); tab.Location=new Point(20,101+i*51);
                ((DeskButton)tab).Glyph=glyphs[i]; ((DeskButton)tab).Navigation=true;
                tab.FlatAppearance.BorderSize=0; rail.Controls.Add(tab);
            }
            body.Controls.Add(devices); body.Controls.Add(local); body.Controls.Add(direct);

            devices.Controls.Add(Caption("我的设备",25,true));
            devices.Controls.Add(list);
            refreshLine=Line(Button("刷新列表", RefreshDevices)); devices.Controls.Add(refreshLine);
            BuildSettings();
            BuildDirect();
            ShowDevices(new Device[0]); Page(0);
            RefreshSession();
            Shown+=async (s,e)=>await CheckAtStartup();
        }
        internal Task Page(int page)
        {
            currentPage=page;
            pageNotice.Text="";
            UpdateFooter();
            devices.Visible = page == 0; local.Visible = page == 1; direct.Visible = page == 2;
            bodyScroll.ScrollTo(0);
            for (int i=0;i<tabs.Length;i++) { ((DeskButton)tabs[i]).Selected=i==page; tabs[i].Invalidate(); }
            if(page==1){RefreshAccessSurface();return ReadStartupSetting();}
            return Task.FromResult(0);
        }
        string LocalId()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\DoveDesk\Devices"))
            {
                string slot = "uid-" + user.uid;
                string id = key.GetValue(slot) as string;
                if (id == null) { id = Guid.NewGuid().ToString("N"); key.SetValue(slot,id); }
                return id;
            }
        }
        async Task ResetAccount()
        {
            updateTarget=null;
            deviceVersions.Clear();
            ClearStartupView();StopPeer(); user = null; account.Text = "登录"; address.Clear(); ShowDevices(new Device[0]); RefreshAccessSurface();
            await StopAccess();
        }
        static async Task StopAccess()
        {
            if(!await Task.Run(()=>HostLifetime.Stop()))
                throw new InvalidOperationException("Windows 未确认接入服务已停止，请检查 Apollo 服务状态。");
        }
        async Task RefreshDevices()
        {
            if (user == null) { status.Text = "请先登录 dove.best 查看绑定设备。"; return; }
            UpdateDeviceCatalog(await accounts.Devices()); status.Text = "设备列表已同步。";
            if (peer == null && deviceRows.Any(d=>d.id==LocalId())) await StartPeer(AutoReceive());
        }
        static bool AutoReceive(){return LocalSecrets.Get("receive")!="off" && HostLifetime.Managed && Availability.Running();}
        async Task RegisterThisComputer()
        {
            string name=Environment.MachineName;
            UpdateDeviceCatalog(await accounts.Devices(new { op="register", id=LocalId(), name=name.Length>64?name.Substring(0,64):name, address="" }));
            await StartPeer(AutoReceive());
        }
        void ShowDevices(Device[] items, string knownLocalId = null)
        {
            deviceRows = items;
            var visibleAccount=user??(startupView==null?null:startupView.account);
            account.Visible=visibleAccount!=null;
            account.Enabled=user!=null;
            if(visibleAccount!=null)account.Text=visibleAccount.username;
            if (refreshLine!=null) refreshLine.Visible=user!=null;
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            if (items.Length == 0)
            {
                var empty = new DeskCard { Width = 667, Height = 205, Featured=true, BackColor=Theme.BlueTint };
                var title = Caption(restoringView ? "正在恢复设备列表" : user == null ? "连接另一台电脑" : "添加你的第一台设备",19,true);
                var hint = Caption(restoringView ? "正在同步登录和设备状态。" : user == null ?
                    "使用 dove.best 账号同步设备列表。" : "绑定此电脑后，在另一台电脑登录同一账号即可看到。",10,false);
                title.Location = new Point(27,42); hint.Location = new Point(29,88); hint.ForeColor=Theme.Quiet;
                title.BackColor=empty.BackColor; hint.BackColor=empty.BackColor;
                empty.Controls.Add(title); empty.Controls.Add(hint);
                if(!restoringView){
                    var cta=user==null ? Button("登录",Account) : Button("绑定此电脑",Bind);
                    cta.Location=new Point(29,130); ((DeskButton)cta).Primary=true; empty.Controls.Add(cta);
                }
                list.Controls.Add(empty); return;
            }
            string own = knownLocalId ?? (user==null?null:LocalId());
            foreach (var device in items)
            {
                bool self=device.id==own, reachable=online.Contains(device.id);
                var row = new DeskCard { Width = 667, Height = 79, Margin = new Padding(0,0,0,7) };
                var name = Caption(device.name,12,true); name.Location = new Point(76,8); name.AutoSize = false; name.Size = new Size(360,23); name.AutoEllipsis = true;
                var state = Caption(self ? "本机" : reachable ? "● 可连接" : signedIn.Contains(device.id) ?
                    "● 已登录" : signalUp ? "○ 离线" : "○ 正在获取在线状态",9,false);
                string version=DeviceVersion(device.id);
                if(!self && signalUp && !String.IsNullOrEmpty(version))state.Text+="   ·   v"+version;
                state.Location = new Point(77,38); state.ForeColor=reachable?Color.FromArgb(12,113,83):Theme.Quiet; row.Controls.Add(name); row.Controls.Add(state);
                row.Controls.Add(new MonitorMark {Left=18,Top=15});
                var action = self ? Button("设置", () => Page(1)) : Button("连接", () => ConnectDevice(device));
                action.Enabled=self || user!=null;
                action.Location = new Point(564,18); row.Controls.Add(action); list.Controls.Add(row);
                if (!self) {
                    if (reachable) ((DeskButton)action).Primary=true;
                    if(updateTarget==device.id || (reachable && DeviceNeedsUpdate(version,publishedVersion))) {
                        var update=Button(updateTarget==device.id?updateState:"更新",()=>UpdateDevice(device));
                        update.SetBounds(472,18,80,36);
                        update.Enabled=updateTarget==null;
                        action.Enabled=updateTarget!=device.id && user!=null;
                        row.Controls.Add(update);
                    }
                }
            }
        }
        async Task Bind()
        {
            if (user == null) throw new InvalidOperationException("请先登录 dove.best。");
            var ips = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address).Where(ip => {
                    var b = ip.GetAddressBytes(); return b[0]==10 || (b[0]==192 && b[1]==168) || (b[0]==172 && b[1]>=16 && b[1]<=31) || (b[0]==100 && b[1]>=64 && b[1]<=127);
                }).Select(ip => ip.ToString()).Distinct().OrderByDescending(ip => ip.StartsWith("100.")).ToArray();
            if (ips.Length == 0) throw new InvalidOperationException("未发现局域网或 VPN 地址。");
            TextBox name; DeskPicker deviceAddress;
            using (var dlg=DeskDialogs.Device(Environment.MachineName,ips,out name,out deviceAddress))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                UpdateDeviceCatalog(await accounts.Devices(new { op = "bind", id = LocalId(), name = name.Text, address = deviceAddress.Text }));
            }
            await Page(0); status.Text = "此电脑已绑定。";
            if (peer == null && DirectPeer.Elevated()) await StartPeer(AutoReceive());
        }
    }
}
