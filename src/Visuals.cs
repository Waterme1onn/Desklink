using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskLink
{
    internal static class Brand
    {
        internal static Icon Icon(int size)
        {
            using(var stream=typeof(Brand).Assembly.GetManifestResourceStream("DoveDesk.ico"))
                return new Icon(stream,size,size);
        }
        internal static Bitmap Mark()
        {
            using(var stream=typeof(Brand).Assembly.GetManifestResourceStream("DoveDesk.png"))
            using(var original=new Bitmap(stream))return new Bitmap(original);
        }
    }
    internal static class Theme
    {
        public static readonly Color Ink = Color.FromArgb(33,36,54);
        public static readonly Color Quiet = Color.FromArgb(90,98,125);
        public static readonly Color Accent = Color.FromArgb(105,139,240);
        public static readonly Color AccentDark = Color.FromArgb(39,77,183);
        public static readonly Color Canvas = Color.FromArgb(244,247,252);
        public static readonly Color Rail = Color.FromArgb(249,251,254);
        public static readonly Color BlueTint = Color.FromArgb(232,239,255);
        public static readonly Color Border = Color.FromArgb(219,227,243);
        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int diameter = radius * 2;
            path.AddArc(r.Left,r.Top,diameter,diameter,180,90);
            path.AddArc(r.Right-diameter,r.Top,diameter,diameter,270,90);
            path.AddArc(r.Right-diameter,r.Bottom-diameter,diameter,diameter,0,90);
            path.AddArc(r.Left,r.Bottom-diameter,diameter,diameter,90,90);
            path.CloseFigure();
            return path;
        }
    }
    internal class DeskButton : Button
    {
        bool hover, pressed;
        public string Glyph;
        public bool CenterGroup, Navigation, Selected, Primary, Quiet, Dropdown;
        public DeskButton()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque,true);
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            UseVisualStyleBackColor=false;
        }
        protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=false; pressed=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed=e.Button==MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed=false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) {base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e) {base.OnLostFocus(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            Color surface=Parent==null?Theme.Canvas:Parent.BackColor;
            g.Clear(surface);
            if(Width<8||Height<8)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Color fill=Primary ? (!Enabled?Color.FromArgb(138,156,198):hover||pressed?Color.FromArgb(31,65,161):Theme.AccentDark) : Selected ? Theme.BlueTint
                : hover ? Color.FromArgb(236,242,252) : Navigation||Quiet ? surface : Color.White;
            Color fg=Primary ? Color.White : (Selected ? Theme.AccentDark : Theme.Ink);
            using (var brush=new SolidBrush(fill))
            using (var path=Theme.Rounded(new Rectangle(1,1,Width-3,Height-3),Math.Min(Navigation?12:9,(Height-3)/2))) {
                g.FillPath(brush,path);
                if ((!Navigation && !Primary && !Quiet) || Focused && ShowFocusCues)
                    using (var pen=new Pen(Focused && ShowFocusCues?Theme.Accent:Theme.Border)) g.DrawPath(pen,path);
            }
            if(CenterGroup){
                var flags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
                using(var glyphFont=new Font("Segoe MDL2 Assets",12)){
                    int gap=9;
                    int a=TextRenderer.MeasureText(g,Glyph,glyphFont,Size.Empty,flags).Width;
                    int b=Math.Min(Width-a-gap-8,TextRenderer.MeasureText(g,Text,Font,Size.Empty,flags).Width);
                    int x=(Width-a-b-gap)/2;
                    TextRenderer.DrawText(g,Glyph,glyphFont,new Rectangle(x,0,a,Height),fg,flags);
                    TextRenderer.DrawText(g,Text,Font,new Rectangle(x+a+gap,0,b,Height),fg,flags|TextFormatFlags.EndEllipsis);
                }
                return;
            }
            bool leftAlign=Navigation||Dropdown;
            int start=Navigation?45:Dropdown?12:5;
            var textRect=new Rectangle(start,0,Width-start-(Dropdown?29:5),Height);
            TextRenderer.DrawText(g,Text,Font,textRect,Enabled||Primary?fg:Theme.Quiet,TextFormatFlags.VerticalCenter |
                (leftAlign?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter) | TextFormatFlags.EndEllipsis);
            if(Dropdown) {
                int x=Width-20,y=Height/2;
                using(var arrow=new Pen(Theme.Quiet,1.4f))g.DrawLines(arrow,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
            }
            if (!String.IsNullOrEmpty(Glyph)) {
                using (var font=new Font("Segoe MDL2 Assets",12)) TextRenderer.DrawText(g,Glyph,font,new Rectangle(12,0,25,Height),fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            }
        }
    }
    internal sealed class AccountButton : Button
    {
        bool hover;
        internal AccountButton()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
            Cursor=Cursors.Hand;AccessibleName="账号设置";
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Parent==null?Theme.Canvas:Parent.BackColor);
            if(Width<68 || Height<26)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(hover || Focused && ShowFocusCues){
                using(var path=Theme.Rounded(new Rectangle(1,1,Width-3,Height-3),12))
                using(var fill=new SolidBrush(Color.White))g.FillPath(fill,path);
            }
            ProfileArt.Avatar(g,new Rectangle(7,(Height-30)/2,30,30));
            using(var name=new Font("Microsoft YaHei UI",9.5f,FontStyle.Bold))
                TextRenderer.DrawText(g,Text,name,new Rectangle(44,0,Width-67,Height),Theme.Ink,
                    TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            using(var pen=new Pen(Theme.Quiet,1.5f)){
                int x=Width-14,y=Height/2;
                g.DrawLines(pen,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
            }
        }
    }
    internal sealed class DeskPicker : DeskButton
    {
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        internal object SelectedItem {get;private set;}
        internal DeskPicker()
        {
            Dropdown=true; Height=40; Cursor=Cursors.Hand;
            menu.BackColor=Color.White;
            menu.ForeColor=Theme.Ink;
            menu.ShowImageMargin=false;
            menu.Renderer=new ToolStripProfessionalRenderer(new PickerColors()) {RoundedEdges=false};
        }
        internal void Choices(object[] values)
        {
            menu.Items.Clear();
            foreach(object item in values){
                var option=new ToolStripMenuItem(item.ToString()) {AutoSize=false,Height=34,ForeColor=Theme.Ink};
                option.Click+=(s,e)=>SelectItem(item);
                menu.Items.Add(option);
            }
            SelectItem(values.Length==0?null:values[0]);
        }
        internal void SelectItem(object item)
        {
            SelectedItem=item;Text=item==null?"":item.ToString();
            foreach(ToolStripItem option in menu.Items)
                option.ForeColor=option.Text==Text?Theme.AccentDark:Theme.Ink;
        }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if(menu.Items.Count==0)return;
            menu.Font=Font;
            foreach(ToolStripItem item in menu.Items)item.Width=Math.Max(Width-4,80);
            menu.Show(this,new Point(0,Height+2));
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Down){OnClick(EventArgs.Empty);e.Handled=true;}
            base.OnKeyDown(e);
        }
        protected override void Dispose(bool disposing){if(disposing)menu.Dispose();base.Dispose(disposing);}
        sealed class PickerColors : ProfessionalColorTable
        {
            public override Color MenuBorder {get{return Theme.Border;}}
            public override Color MenuItemSelected {get{return Theme.BlueTint;}}
            public override Color MenuItemBorder {get{return Theme.BlueTint;}}
            public override Color ToolStripDropDownBackground {get{return Color.White;}}
        }
    }
    internal class DeskCard : Panel
    {
        public bool Featured, SoftShadow;
        public DeskCard()
        {
            DoubleBuffered=true;
            BackColor=Color.White;
            SetStyle(ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Theme.Canvas : Parent.BackColor);
            if(Width<40||Height<40)return;
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            var body=SoftShadow?new Rectangle(5,5,Width-11,Height-11):new Rectangle(1,1,Width-4,Height-6);
            if(SoftShadow) {
                for(int spread=5;spread>=1;spread--) {
                    var layer=Rectangle.Inflate(body,spread,spread);
                    using(var glow=Theme.Rounded(layer,18+spread))
                    using(var shadow=new SolidBrush(Color.FromArgb(7-spread,44,46,93)))g.FillPath(shadow,glow);
                }
            } else {
                using (var glow=Theme.Rounded(new Rectangle(2,5,Width-5,Height-7),19))
                using (var shadow=new SolidBrush(Color.FromArgb(12,39,41,84))) g.FillPath(shadow,glow);
            }
            using (var path=Theme.Rounded(body,18))
            using (var brush=new SolidBrush(BackColor)) {
                g.FillPath(brush,path);
                using (var border=new Pen(Theme.Border)) g.DrawPath(border,path);
            }
            if(Featured) {
                var state=g.Save();
                g.TranslateTransform(Width-246,(Height-141)/2f);
                LinkArt.Draw(g);
                g.Restore(state);
            }
        }
    }
    internal static class LinkArt
    {
        public static void Draw(Graphics g)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var orbit=new Pen(Color.FromArgb(182,203,246),1))
            using (var route=new Pen(Theme.Accent,1.8f))
            using (var ink=new Pen(Theme.Accent,2))
            using (var white=new SolidBrush(Color.FromArgb(249,249,255)))
            using (var accent=new SolidBrush(Theme.Accent)) {
                g.DrawEllipse(orbit,30,8,175,123); g.DrawEllipse(orbit,48,17,143,102);
                route.DashStyle=DashStyle.Dot;
                g.DrawBezier(route,75,87,103,75,120,48,155,43);
                g.FillEllipse(accent,111,60,7,7);
                var boxes=new[] {new Rectangle(42,64,54,43),new Rectangle(143,23,55,44)};
                foreach (var box in boxes) {
                    using (var path=Theme.Rounded(box,10)) {g.FillPath(white,path);g.DrawPath(orbit,path);}
                    int x=box.Left+14,y=box.Top+10;
                    g.DrawRectangle(ink,x,y,25,16);g.DrawLine(ink,x+12,y+16,x+12,y+21);
                    g.DrawLine(ink,x+7,y+21,x+17,y+21);
                }
                g.FillEllipse(accent,199,73,4,4);g.FillEllipse(accent,29,50,5,5);
            }
        }
    }
}
