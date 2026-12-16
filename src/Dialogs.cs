using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class DeskDialog : Form
    {
        readonly DeskButton close;
        DeskButton cancelButton;

        internal DeskDialog(string title,string subtitle,int height,string glyph,int subtitleHeight=38,int width=420)
        {
            DoubleBuffered=true;
            if(Animations)Opacity=0;
            Text=title;
            Font=new Font("Microsoft YaHei UI",10);
            FormBorderStyle=FormBorderStyle.None;
            BackColor=Color.White;
            AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(width,height);
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            if(!String.IsNullOrEmpty(glyph)){
                var badge=new Label {
                    Font=new Font("Segoe MDL2 Assets",15), Text=glyph,
                    Location=new Point(30,26), Size=new Size(42,42), TextAlign=ContentAlignment.MiddleCenter,
                    BackColor=Theme.BlueTint, ForeColor=Theme.AccentDark
                };
                using(var radius=Theme.Rounded(new Rectangle(0,0,42,42),11)) badge.Region=new Region(radius);
                Controls.Add(badge);
            }
            close=Action("×", false);
            close.Quiet=true; close.Location=new Point(width-48,14); close.Size=new Size(34,32);
            close.AccessibleName="关闭";
            close.DialogResult=DialogResult.Cancel;
            Controls.Add(close); CancelButton=close;
            int titleTop=String.IsNullOrEmpty(glyph)?29:82;
            Controls.Add(Copy(title,30,titleTop,width-88,31,subtitle==null?15:18,true));
            if(subtitle!=null)Controls.Add(Copy(subtitle,31,titleTop+39,width-65,subtitleHeight,9.5f,false));
        }

        internal static bool Animations{get{return SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast && !SystemInformation.TerminalServerSession;}}
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x02000000;return p;}
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(IsDisposed || Disposing)return;
            new WindowShadow(this,16).Attach();
            if(Opacity>=1)return;
            PerformLayout();Refresh();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var fade=new Timer{Interval=15};
            fade.Tick+=(s,args)=>{
                double t=Math.Min(1,clock.Elapsed.TotalMilliseconds/130);
                Opacity=1-Math.Pow(1-t,3);
                if(t>=1)fade.Dispose();
            };
            Disposed+=(s,args)=>fade.Dispose();
            fade.Start();
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(Width<30 || Height<30)return;
            var old=Region;
            using(var path=Theme.Rounded(new Rectangle(0,0,Width,Height),16)) Region=new Region(path);
            if(old!=null)old.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Theme.Rounded(new Rectangle(0,0,Width-1,Height-1),16))
            using(var border=new Pen(Theme.Border)) e.Graphics.DrawPath(border,path);
            base.OnPaint(e);
        }
        internal static Label Copy(string text,int x,int y,int width,int height,float size,bool strong)
        {
            return new Label {
                Location=new Point(x,y),Size=new Size(width,height),Text=text,
                Font=new Font("Microsoft YaHei UI",size,strong?FontStyle.Bold:FontStyle.Regular),
                ForeColor=strong?Theme.Ink:Theme.Quiet,BackColor=Color.White
            };
        }
        internal static DeskButton Action(string text,bool primary)
        {
            return new DeskButton {Text=text,Primary=primary,Height=39,Width=108,Cursor=Cursors.Hand};
        }
        internal void Actions(DeskButton submit,bool includeCancel=true)
        {
            var y=ClientSize.Height-64;
            submit.Location=new Point(ClientSize.Width-30-submit.Width,y);
            Controls.Add(submit); AcceptButton=submit;
            if(includeCancel) {
                cancelButton=Action("取消",false);
                cancelButton.DialogResult=DialogResult.Cancel; cancelButton.Width=76;
                cancelButton.Location=new Point(submit.Left-86,y); Controls.Add(cancelButton);
            }
        }
        internal void Submitting(bool value)
        {
            close.Enabled=!value;
            if(cancelButton!=null)cancelButton.Enabled=!value;
        }
        internal static DialogResult Prompt(IWin32Window owner,string title,string description,string action,bool cancel=true)
        {
            int height;
            using(var font=new Font("Microsoft YaHei UI",9.5f))
                height=Math.Max(260,Math.Min(474,201+TextRenderer.MeasureText(description,font,new Size(355,400),TextFormatFlags.WordBreak).Height));
            using(var dialog=new DeskDialog(title,description,height,cancel?"\uE895":"\uE783",height-190)) {
                var button=Action(action,true); button.Width=126; button.DialogResult=DialogResult.OK;
                dialog.Actions(button,cancel);
                if(owner!=null)return dialog.ShowDialog(owner);
                dialog.StartPosition=FormStartPosition.CenterScreen;
                return dialog.ShowDialog();
            }
        }
    }

    internal sealed class InputWell : Panel
    {
        internal readonly TextBox Input;
        internal InputWell(string caption,int top,int maxLength,bool secret=false)
        {
            Location=new Point(30,top); Size=new Size(360,65);
            BackColor=Color.White;
            DoubleBuffered=true;
            Controls.Add(DeskDialog.Copy(caption,0,0,355,18,9,true));
            Input=new TextBox {
                BorderStyle=BorderStyle.None, ForeColor=Theme.Ink, BackColor=Color.White,
                Location=new Point(12,35),Width=334,MaxLength=maxLength,UseSystemPasswordChar=secret,
                AccessibleName=caption
            };
            Input.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            Input.GotFocus+=(s,e)=>Invalidate();
            Input.LostFocus+=(s,e)=>Invalidate();
            Click+=(s,e)=>Input.Focus();
            Controls.Add(Input);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=Theme.Rounded(new Rectangle(0,23,Width-2,41),9))
            using(var line=new Pen(Input.Focused?Theme.Accent:Theme.Border,Input.Focused?1.5f:1f)) {
                e.Graphics.FillPath(Brushes.White,outline);e.Graphics.DrawPath(line,outline);
            }
            base.OnPaint(e);
        }
    }

    internal static class DeskDialogs
    {
        internal static DeskDialog Account(DoveUser user,Device[] devices,string localId,Func<string,string> state=null)
        {
            int rowsHeight=Math.Max(1,Math.Min(4,devices.Length))*52;
            var dialog=new DeskDialog("个人账号",null,329+rowsHeight,null,width:540);
            var banner=new ProfileBanner {Location=new Point(30,73),Size=new Size(480,124)};
            var name=DeskDialog.Copy(user.username,105,27,255,36,16,true);
            name.AutoEllipsis=true;name.UseMnemonic=false;
            var domain=DeskDialog.Copy("dove.best",372,32,90,24,9,true);
            domain.ForeColor=Theme.AccentDark;
            DateTimeOffset created;
            var date=DateTimeOffset.TryParse(user.createdAt,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out created)?
                created.ToLocalTime().ToString("yyyy.MM.dd"):"暂无记录";
            var uid=DeskDialog.Copy("UID  "+user.uid,106,73,118,24,9.5f,false);
            uid.AutoEllipsis=true;uid.Cursor=Cursors.Hand;uid.AccessibleName="复制 UID";
            uid.Click+=(s,e)=>{
                try{Clipboard.SetText(user.uid.ToString());uid.Text="已复制 UID";}
                catch(System.Runtime.InteropServices.ExternalException){uid.Text="剪贴板忙";}
            };
            var since=DeskDialog.Copy("注册于  "+date,225,73,203,24,9.5f,false);
            foreach(var label in new[]{name,domain,uid,since}){
                label.BackColor=Color.Transparent;banner.Controls.Add(label);
            }
            dialog.Controls.Add(banner);
            var title=DeskDialog.Copy("已绑定设备",31,218,160,28,11,true);
            var count=DeskDialog.Copy(devices.Length+" 台",400,217,103,25,9,false);
            count.TextAlign=ContentAlignment.MiddleRight;
            dialog.Controls.AddRange(new Control[]{title,count});
            var list=new ScrollViewport{Location=new Point(30,248),Size=new Size(500,rowsHeight+2),BackColor=Color.White,AccessibleName="已绑定设备"};
            var rows=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,FlowDirection=FlowDirection.TopDown,Margin=Padding.Empty};
            if(devices.Length==0)rows.Controls.Add(DeskDialog.Copy("还没有绑定设备",0,0,450,48,10,false));
            foreach(var device in devices.OrderByDescending(item=>item.id==localId)){
                bool own=device.id==localId;
                var row=new Panel{Size=new Size(476,52),Margin=Padding.Empty,BackColor=Color.White};
                var mark=new Label{Font=new Font("Segoe MDL2 Assets",13),Text="\uE7F4",ForeColor=Theme.AccentDark,
                    Location=new Point(2,8),Size=new Size(36,36),TextAlign=ContentAlignment.MiddleCenter,BackColor=Theme.BlueTint};
                using(var outline=Theme.Rounded(new Rectangle(0,0,36,36),10))mark.Region=new Region(outline);
                var deviceName=DeskDialog.Copy(device.name??"未命名设备",50,8,316,36,10,true);
                deviceName.AutoEllipsis=true;deviceName.UseMnemonic=false;deviceName.TextAlign=ContentAlignment.MiddleLeft;
                string label=own?"本机":state==null?"已绑定":state(device.id);
                var status=DeskDialog.Copy(label,366,8,106,36,9,false);
                status.TextAlign=ContentAlignment.MiddleRight;
                status.ForeColor=own?Theme.AccentDark:label=="在线"?Color.FromArgb(10,142,105):Theme.Quiet;
                row.Controls.AddRange(new Control[]{mark,deviceName,status});
                if(rows.Controls.Count>0)row.Controls.Add(new Panel{Location=new Point(53,0),Size=new Size(416,1),BackColor=Theme.Canvas});
                rows.Controls.Add(row);
            }
            list.Mount(rows);dialog.Controls.Add(list);
            var signOut=DeskDialog.Action("退出登录",false);
            signOut.Quiet=true;signOut.Glyph="\uE8AC";signOut.CenterGroup=true;
            signOut.Location=new Point(20,dialog.ClientSize.Height-64);signOut.DialogResult=DialogResult.OK;
            var done=DeskDialog.Action("完成",true);done.DialogResult=DialogResult.Cancel;done.Width=94;
            dialog.Controls.Add(signOut);dialog.Actions(done,false);
            dialog.ActiveControl=list;
            return dialog;
        }
        internal static DeskDialog Login(Func<string,string,Task> authenticate,bool local=false)
        {
            var dialog=new DeskDialog(local?"绑定本机接入组件":"登录 Desklink",
                local?"已有 Apollo 配置时，输入本机组件的管理账号。":"在两台电脑使用同一个 dove.best 账号，即可看到彼此。",412,"\uE77B");
            var name=new InputWell(local?"本机管理用户名":"dove.best 用户名",169,local?128:24);
            var password=new InputWell("密码",239,256,true);
            var error=DeskDialog.Copy("",30,309,360,34,9,false);
            error.ForeColor=Color.FromArgb(157,51,69);
            var submit=DeskDialog.Action("登录",true);
            dialog.Controls.AddRange(new Control[]{name,password,error});
            dialog.Actions(submit);
            name.TabIndex=0;password.TabIndex=1;submit.TabIndex=2;
            dialog.Shown+=(s,e)=>dialog.BeginInvoke(new Action(()=>name.Input.Focus()));
            bool sending=false;
            dialog.FormClosing+=(s,e)=>{if(sending && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            submit.Click+=async (s,e)=>{
                if(sending)return;
                if(string.IsNullOrWhiteSpace(name.Input.Text)||password.Input.Text.Length==0) {
                    error.Text="请输入用户名和密码。";
                    if(string.IsNullOrWhiteSpace(name.Input.Text))name.Input.Focus();else password.Input.Focus();
                    return;
                }
                sending=true;dialog.Submitting(true);submit.Enabled=false;submit.Text="登录中…";error.Text="";
                bool complete=false;
                try {
                    await authenticate(name.Input.Text,password.Input.Text);
                    complete=true;
                } catch(Exception ex){error.Text=ex.GetBaseException().Message;}
                finally {
                    sending=false;
                    if(!dialog.IsDisposed){dialog.Submitting(false);submit.Enabled=true;submit.Text="登录";}
                }
                if(complete&&!dialog.IsDisposed){password.Input.Clear();dialog.DialogResult=DialogResult.OK;}
            };
            return dialog;
        }
        internal static DeskDialog Device(string defaultName,string[] locations,out TextBox name,out DeskPicker address)
        {
            var dialog=new DeskDialog("绑定此电脑","设置设备列表里的名称，并选择用于直接连接的地址。",378,"\uE7F4");
            var nameField=new InputWell("设备名称",164,64);
            name=nameField.Input;name.Text=defaultName;
            address=new DeskPicker {Left=30,Top=258,Width=360,Height=41,AccessibleName="连接地址"};
            address.Choices(locations);
            dialog.Controls.AddRange(new Control[]{nameField,DeskDialog.Copy("连接地址",30,234,360,21,9,true),address});
            var submit=DeskDialog.Action("保存设备",true);submit.DialogResult=DialogResult.OK;dialog.Actions(submit);
            return dialog;
        }
    }
}
