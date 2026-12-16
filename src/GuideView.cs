using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class GuideView : ScrollViewport
    {

        readonly Font chapterFont=new Font("Microsoft YaHei UI",11,FontStyle.Bold);
        readonly Font bodyFont=new Font("Microsoft YaHei UI",10);
        readonly List<Control> lines=new List<Control>();

        internal GuideView(string text,bool skipVersion=true,bool versionsOnly=false)
        {
            BackColor=Color.FromArgb(248,249,253);
            AccessibleName="更新或说明正文";
            var blocks=text.Replace("\r","").Trim().Split(new[]{"\n\n"},StringSplitOptions.RemoveEmptyEntries);
            int first=skipVersion?1:0;
            for(int i=first;i<blocks.Length;i++){
                string[] parts=blocks[i].Trim().Split('\n');
                bool heading=!versionsOnly || System.Text.RegularExpressions.Regex.IsMatch(parts[0],@"^v\d+\.\d+\.\d+(?:$|\s)");
                if(i>first && heading)AddRule();
                if(!versionsOnly && parts[0]=="远控操作速查"){
                    var graphic=new PictureBox {Image=ShortcutGraphic(),SizeMode=PictureBoxSizeMode.Zoom,
                        AccessibleName=String.Join(" ",parts),AccessibleRole=AccessibleRole.Graphic};
                    lines.Add(graphic);content.Controls.Add(graphic);
                    continue;
                }
                AddLine(parts[0],heading);
                for(int j=1;j<parts.Length;j++)
                    if(!String.IsNullOrWhiteSpace(parts[j]))AddLine(parts[j],false);
            }
        }
        static void Box(Graphics g,Color color,int x,int y,int w,int h,int radius)
        {
            using(var path=Theme.Rounded(new Rectangle(x,y,w,h),radius))
            using(var fill=new SolidBrush(color))g.FillPath(fill,path);
        }
        static void Caption(Graphics g,string text,int x,int y,int w,int h,int size,Color color,bool bold=false,bool center=false,string face="Microsoft YaHei UI")
        {
            using(var font=new Font(face,size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var fmt=new StringFormat {Alignment=center?StringAlignment.Center:StringAlignment.Near,
                LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                g.DrawString(text,font,brush,new RectangleF(x,y,w,h),fmt);
        }
        internal static Bitmap ShortcutGraphic()
        {
            var image=new Bitmap(1440,864);
            using(var g=Graphics.FromImage(image)){
                g.ScaleTransform(2,2);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(248,249,253));
                var ink=Theme.Ink;var blue=Theme.AccentDark;var muted=Color.FromArgb(78,94,124);
                var light=Color.FromArgb(234,240,255);
                Caption(g,"远控操作速查",0,0,210,30,19,ink,true);
                Caption(g,"使用快捷键前，先点击远程画面",390,1,330,30,14,muted,false,true);
                Box(g,Color.FromArgb(29,38,60),0,43,720,49,13);
                var icons=new[]{"P2P  ·  16 ms","\uE740","≡","⇄","⚙","×"};
                var names=new[]{"拖动文字移位","切换全屏","性能统计","文件传输","会话设置","隐藏悬浮条"};
                for(int i=0;i<6;i++){
                    int x=i*120;
                    if(i>0)using(var pen=new Pen(Color.FromArgb(63,76,104)))g.DrawLine(pen,x,56,x,79);
                    Caption(g,icons[i],x,42,120,49,i==0?15:i==1?19:24,Color.White,false,true,i==1?"Segoe MDL2 Assets":i==3?"Segoe UI Symbol":"Segoe UI");
                    Caption(g,names[i],x,94,120,34,15,ink,true,true);
                }
                Box(g,light,0,134,720,43,11);
                Box(g,blue,15,141,20,29,6);
                Caption(g,"‹",15,138,20,31,22,Color.White,true,true,"Segoe UI");
                Caption(g,"悬浮条隐藏后，点画面右侧边缘的「＜」找回。也可在「我的设备」点「显示悬浮条」。",45,134,672,43,14,blue);
                Box(g,Color.White,0,190,720,180,14);
                string[] keys={"F11","Esc","Ctrl Alt H","Ctrl Alt Shift Q"};
                string[] verbs={"切换全屏","退出全屏","显示 / 隐藏悬浮条","断开远控"};
                string[] notes={"再次按下可恢复原窗口","保持连接，窗口模式下发给远端","全屏和窗口模式都可用","也可点远程窗口右上角的 ×"};
                for(int i=0;i<4;i++){
                    int y=190+i*45,x=16;
                    if(i>0)using(var pen=new Pen(light))g.DrawLine(pen,16,y,704,y);
                    foreach(var k in keys[i].Split(' ')){
                        if(x!=16){Caption(g,"+",x,y,19,45,14,muted,false,true);x+=19;}
                        int w=k.Length>4?52:k.Length==1?32:45;
                        Box(g,Color.FromArgb(198,211,240),x,y+10,w,28,7);
                        Box(g,light,x,y+9,w,27,7);
                        Caption(g,k,x,y+8,w,28,14,blue,true,true,"Segoe UI");
                        x+=w;
                    }
                    Caption(g,verbs[i],270,y,170,45,15,ink,true);
                    Caption(g,notes[i],438,y,275,45,14,muted);
                }
                Caption(g,"被控端",1,382,72,38,15,blue,true);
                Caption(g,"在「我的设备」底部点「结束被控」，或右键托盘图标结束被控。",71,382,648,38,15,ink);
            }
            return image;
        }
        void AddRule()
        {
            var rule=new Panel {BackColor=Color.FromArgb(228,230,240)};
            lines.Add(rule);content.Controls.Add(rule);
        }
        void AddLine(string text,bool heading)
        {
            var line=new Label {Text=text,Font=heading?chapterFont:bodyFont,ForeColor=heading?Theme.AccentDark:Theme.Ink,
                BackColor=BackColor,UseMnemonic=false};
            lines.Add(line);content.Controls.Add(line);
        }
        protected override void LayoutContent()
        {

            if(Width<60 || Height<40 || lines==null)return;

            int x=19,y=18,width=viewport.Width-36;
            foreach(var line in lines){
                if(line is PictureBox){
                    var image=((PictureBox)line).Image;
                    int h=width*image.Height/image.Width;
                    line.SetBounds(x,y,width,h);
                    y+=h+9;
                } else if(line is Label) {
                    var style=TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix;
                    int height=TextRenderer.MeasureText(line.Text,line.Font,new Size(width,0),style).Height+2;
                    line.SetBounds(x,y,width,height);
                    y+=height+(line.Font==chapterFont?7:5);
                } else {
                    line.SetBounds(x,y+7,width,1);
                    y+=22;
                }
            }
            content.Size=new Size(viewport.Width,y+14);

        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && lines!=null)foreach(var line in lines){
                var picture=line as PictureBox;
                if(picture!=null && picture.Image!=null){picture.Image.Dispose();picture.Image=null;}
            }
            base.Dispose(disposing);
            if(disposing){chapterFont.Dispose();bodyFont.Dispose();}
        }
    }
}
