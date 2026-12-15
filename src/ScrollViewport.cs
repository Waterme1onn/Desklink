using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskLink
{
    internal class ScrollViewport : Control
    {
        protected readonly Panel viewport=new Panel(), content=new Panel();
        int offset, dragAnchor=-1;
        bool hover;

        internal ScrollViewport()
        {
            DoubleBuffered=true;
            SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
            TabStop=true;
            viewport.Controls.Add(content);
            Controls.Add(viewport);
            content.SizeChanged+=(s,e)=>ScrollTo(offset);
        }
        internal void Mount(FlowLayoutPanel page)
        {
            content.Controls.Add(page);
            page.SizeChanged+=(s,e)=>content.Size=page.Size;
            content.Size=page.Size;
        }
        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            if(viewport!=null)viewport.BackColor=content.BackColor=BackColor;
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if(viewport==null || Width<24 || Height<4)return;
            viewport.SetBounds(1,1,Width-22,Height-2);
            LayoutContent();
            ScrollTo(offset);
        }
        protected virtual void LayoutContent(){}
        int Limit {get{return Math.Max(0,content.Height-viewport.Height);}}
        Rectangle Track {get{return new Rectangle(Width-13,12,6,Math.Max(0,Height-24));}}
        Rectangle Thumb {
            get {
                var track=Track;
                if(Limit==0 || track.Height<34)return Rectangle.Empty;
                int height=Math.Max(32,track.Height*viewport.Height/content.Height);
                return new Rectangle(track.X,track.Y+(track.Height-height)*offset/Limit,track.Width,height);
            }
        }
        internal void ScrollTo(int value)
        {
            offset=Math.Max(0,Math.Min(Limit,value));
            content.Top=-offset;
            Invalidate(new Rectangle(Math.Max(0,Width-22),0,22,Height));
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(e is HandledMouseEventArgs) ((HandledMouseEventArgs)e).Handled=true;
            ScrollTo(offset-e.Delta/2);
            base.OnMouseWheel(e);
        }
        protected override bool IsInputKey(Keys key)
        {
            switch(key & Keys.KeyCode){
                case Keys.PageUp:case Keys.PageDown:case Keys.Up:case Keys.Down:case Keys.Home:case Keys.End:return true;
                default:return base.IsInputKey(key);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch(e.KeyCode){
                case Keys.PageUp:ScrollTo(offset-viewport.Height+40);break;
                case Keys.PageDown:ScrollTo(offset+viewport.Height-40);break;
                case Keys.Up:ScrollTo(offset-28);break;
                case Keys.Down:ScrollTo(offset+28);break;
                case Keys.Home:ScrollTo(0);break;
                case Keys.End:ScrollTo(Limit);break;
                default:base.OnKeyDown(e);return;
            }
            e.Handled=true;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var thumb=Thumb;
            if(e.Button!=MouseButtons.Left || thumb.IsEmpty || e.X<Width-22)return;
            if(e.Y>=thumb.Top && e.Y<=thumb.Bottom){dragAnchor=e.Y-thumb.Top;Capture=true;}
            else ScrollTo(offset+(e.Y<thumb.Top?-viewport.Height:viewport.Height));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over=e.X>=Width-22;
            if(over!=hover){hover=over;Invalidate();}
            if(dragAnchor<0)return;
            var track=Track;var thumb=Thumb;
            if(!thumb.IsEmpty)ScrollTo((e.Y-dragAnchor-track.Y)*Limit/(track.Height-thumb.Height));
        }
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragAnchor=-1;Capture=false;Invalidate();}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)dragAnchor=-1;}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var thumb=Thumb;
            if(thumb.IsEmpty)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Theme.Rounded(Track,3))
            using(var fill=new SolidBrush(Color.FromArgb(230,232,242)))e.Graphics.FillPath(fill,path);
            using(var path=Theme.Rounded(thumb,3))
            using(var fill=new SolidBrush(hover||dragAnchor>=0?Theme.Accent:Color.FromArgb(162,166,193)))e.Graphics.FillPath(fill,path);
        }
    }
}
