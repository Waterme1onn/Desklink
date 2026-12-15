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
                AddLine(parts[0],heading);
                if(!versionsOnly && parts[0]=="全屏与快捷键"){
                    var graphic=new PictureBox {Image=ShortcutGraphic(),SizeMode=PictureBoxSizeMode.Zoom,
                        AccessibleName="F11 切换全屏，Esc 恢复窗口，保持连接"};
                    lines.Add(graphic);content.Controls.Add(graphic);
                }
                for(int j=1;j<parts.Length;j++)
                    if(!String.IsNullOrWhiteSpace(parts[j]))AddLine(parts[j],false);
            }
        }

        internal static Bitmap ShortcutGraphic()
        {
            var image=new Bitmap(1000,188);
            using(var g=Graphics.FromImage(image))
            using(var title=new Font("Microsoft YaHei UI",27,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var caption=new Font("Microsoft YaHei UI",22,GraphicsUnit.Pixel))
            using(var key=new Font("Segoe UI",29,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var ink=new SolidBrush(Theme.Ink))
            using(var blue=new SolidBrush(Theme.AccentDark))
            using(var muted=new SolidBrush(Color.FromArgb(82,103,149)))
            using(var bg=new SolidBrush(Color.FromArgb(232,239,255)))
            using(var center=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(248,249,253));
                for(int i=0;i<2;i++){
                    int x=i*506;
                    using(var card=Theme.Rounded(new Rectangle(x,4,494,174),24))g.FillPath(bg,card);
                    using(var shadow=Theme.Rounded(new Rectangle(x+32,57,114,82),16))g.FillPath(muted,shadow);
                    using(var cap=Theme.Rounded(new Rectangle(x+32,50,114,82),16))g.FillPath(Brushes.White,cap);
                    g.DrawString(i==0?"F11":"Esc",key,blue,new RectangleF(x+32,50,114,82),center);
                    g.DrawString(i==0?"切换全屏":"退出全屏",title,ink,x+172,47);
                    g.DrawString(i==0?"窗口与全屏之间切换":"恢复窗口，保持连接",caption,muted,x+172,96);
                }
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
                    int h=width*188/1000;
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
