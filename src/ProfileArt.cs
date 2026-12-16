using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskLink
{
    internal static class ProfileArt
    {
        internal static void Avatar(Graphics g,Rectangle rect){
            var save=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(rect.X,rect.Y);
            g.ScaleTransform(rect.Width/64f,rect.Height/64f);
            var circle=new Rectangle(0,0,63,63);
            using(var blue=new LinearGradientBrush(circle,Color.FromArgb(112,181,255),Color.FromArgb(53,77,224),63f))
                g.FillEllipse(blue,circle);
            using(var fold=new SolidBrush(Color.FromArgb(177,206,255))){
                g.FillPolygon(fold,new[]{new Point(12,31),new Point(51,15),new Point(26,48),new Point(23,36)});
                g.FillPolygon(Brushes.White,new[]{new Point(12,31),new Point(51,15),new Point(23,36)});
                g.FillPolygon(Brushes.White,new[]{new Point(27,38),new Point(51,15),new Point(42,49)});
            }
            g.Restore(save);
        }
        internal static void Banner(Graphics g,Rectangle rect){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var state=g.Save();
            g.ScaleTransform(rect.Width/480f,rect.Height/124f);
            using(var path=Theme.Rounded(new Rectangle(0,0,479,123),18))
            using(var sky=new LinearGradientBrush(new Rectangle(0,0,480,124),Color.FromArgb(242,247,255),Color.FromArgb(220,233,255),15f)){
                g.FillPath(sky,path);g.SetClip(path);
                for(int i=0;i<3;i++){
                    using(var wave=new GraphicsPath())
                    using(var hue=new SolidBrush(Color.FromArgb(38+18*i,81,129,246))){
                        wave.AddBezier(150,145,285,61+i*32,323,184-i*26,494,12+i*30);
                        wave.AddLine(494,150,150,150);wave.CloseFigure();
                        g.FillPath(hue,wave);
                    }
                }
                using(var pen=new Pen(Color.FromArgb(180,255,255,255),1.5f)){
                    pen.DashPattern=new float[]{3,4};
                    g.DrawBezier(pen,294,90,344,35,384,120,462,16);
                }
                g.FillEllipse(Brushes.White,20,26,72,72);
                Avatar(g,new Rectangle(24,30,64,64));
            }
            g.Restore(state);
        }
    }
    internal sealed class ProfileBanner : Panel
    {
        internal ProfileBanner(){DoubleBuffered=true;BackColor=Color.White;}
        protected override void OnPaintBackground(PaintEventArgs e){
            e.Graphics.Clear(Color.White);ProfileArt.Banner(e.Graphics,ClientRectangle);
        }
    }
}
