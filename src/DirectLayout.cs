using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class ProfileChoice : DeskButton
    {
        readonly string title, detail;
        internal ProfileChoice(Profile mode)
        {
            Text=AccessibleName=mode.Label;
            title=mode.Resolution.Split('x')[1]+"p  ·  "+mode.Fps+" 帧";
            detail=mode.Label.Split('·')[0].Trim();
            Cursor=Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool active=ClientRectangle.Contains(PointToClient(Cursor.Position)) || (Focused && ShowFocusCues);
            using(var path=Theme.Rounded(new Rectangle(1,1,Width-3,Height-3),11))
            using(var fill=new SolidBrush(Selected?Theme.BlueTint:active?Theme.Canvas:Color.White))
            using(var border=new Pen(Selected||active?Theme.Accent:Theme.Border,Selected?1.5f:1f)) {
                g.FillPath(fill,path);
                g.DrawPath(border,path);
            }
            int x=Width-25,y=Height/2;
            using(var titleFont=new Font("Microsoft YaHei UI",10,FontStyle.Bold))
            using(var detailFont=new Font("Microsoft YaHei UI",8.5f)) {
                TextRenderer.DrawText(g,title,titleFont,new Point(13,y-21),Selected?Theme.AccentDark:Theme.Ink);
                TextRenderer.DrawText(g,detail,detailFont,new Point(13,y+1),Theme.Quiet);
            }
            if(Selected) {
                using(var blue=new SolidBrush(Theme.Accent))g.FillEllipse(blue,x-9,y-9,18,18);
                using(var tick=new Pen(Color.White,1.8f))g.DrawLines(tick,new[]{new Point(x-4,y),new Point(x-1,y+3),new Point(x+4,y-3)});
            }
        }
    }

    internal sealed partial class Desk
    {
        readonly DeskButton[] profileChoices=new DeskButton[Profile.All.Length];
        readonly BitrateSlider defaultRate=new BitrateSlider();
        void RefreshProfiles()
        {
            defaultRate.SetProfile(profile,profile.Rate(null));
            for(int i=0;i<profileChoices.Length;i++) {
                if(profileChoices[i]==null)continue;
                profileChoices[i].Selected=Profile.All[i]==profile;
                profileChoices[i].Invalidate();
            }
        }
        void BuildDirect()
        {
            direct.Controls.Add(Caption("直接连接",25,true));
            const int inset=21, innerWidth=624, cardWidth=667, buttonWidth=118, gutter=12;
            const int fieldTop=80, fieldHeight=65;
            var connection=new DeskCard {Width=cardWidth,Height=166,Margin=new Padding(0,0,0,14)};
            connection.Controls.Add(DeskDialog.Copy("通过地址连接",inset,18,innerWidth,24,12,true));
            connection.Controls.Add(DeskDialog.Copy("输入可访问的电脑地址。跨网络时可从「我的设备」发起连接。",inset,46,innerWidth,20,9,false));
            addressField.Location=new Point(inset,fieldTop);
            addressField.Width=innerWidth-gutter-buttonWidth;
            var connect=(DeskButton)Button("连接桌面",()=>StartClient(null));
            connect.Primary=true;connect.Size=new Size(buttonWidth,43);
            connect.Location=new Point(inset+innerWidth-buttonWidth,fieldTop+fieldHeight-43);
            address.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;connect.PerformClick();}};
            connection.Controls.AddRange(new Control[]{addressField,connect});
            direct.Controls.Add(connection);

            const int optionWidth=(innerWidth-gutter)/2, optionTop=77, optionHeight=62, rowStep=71;
            var quality=new DeskCard {Width=cardWidth,Height=345,Margin=new Padding(0,0,0,14)};
            defaultRate.Location=new Point(inset,293);
            defaultRate.Width=innerWidth;
            defaultRate.SetProfile(profile,profile.Rate(null));
            defaultRate.Committed+=value=>{
                try {LocalSecrets.Save(profile.RateKey(null),value.ToString());}
                catch(Exception error){RefreshProfiles();status.Text=error.GetBaseException().Message;}
            };
            quality.Controls.Add(defaultRate);
            quality.Controls.Add(DeskDialog.Copy("串流画质",inset,18,innerWidth,24,12,true));
            quality.Controls.Add(DeskDialog.Copy("设备单独保存过画质时，优先使用该设备的设置。",inset,46,innerWidth,20,9,false));
            for(int i=0;i<profileChoices.Length;i++){
                var mode=Profile.All[i];
                int column=i%2,row=i/2;
                var choice=new ProfileChoice(mode) {Size=new Size(optionWidth,optionHeight),
                    Location=new Point(inset+column*(optionWidth+gutter),optionTop+row*rowStep),
                    Selected=mode==profile};
                profileChoices[i]=choice;
                choice.Click+=async(s,e)=>await Busy(()=>{
                    LocalSecrets.Save("stream-profile",mode.PreferenceKey);
                    profile=mode;
                    RefreshProfiles();
                    return Task.FromResult(0);
                });
                quality.Controls.Add(choice);
            }
            direct.Controls.Add(quality);
        }
        Task ShowHelp()
        {
            string file=Path.Combine(Kit.Root,"使用说明.txt");
            if(!File.Exists(file))file=Path.Combine(Kit.Root,"..","..","release","使用说明.txt");
            using(var dialog=new DeskDialog("使用说明","Windows 版  ·  "+Updates.Current,547,null,width:606)) {
                const string author="作者  ·  DOVER    ";
                const string domain="dove.best";
                var website=new LinkLabel {Text=author+domain,Location=new Point(31,103),Size=new Size(540,25),
                    Font=new Font("Microsoft YaHei UI",9.5f),ForeColor=Theme.Ink,TextAlign=ContentAlignment.MiddleLeft,
                    LinkArea=new LinkArea(author.Length,domain.Length),
                    LinkColor=Theme.AccentDark,ActiveLinkColor=Theme.Accent,LinkBehavior=LinkBehavior.HoverUnderline};
                website.LinkClicked+=(s,e)=>System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo("https://dove.best/"){UseShellExecute=true});
                dialog.Controls.Add(website);
                var guide=new GuideView(File.ReadAllText(file)) {Location=new Point(30,140),Size=new Size(546,322)};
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
