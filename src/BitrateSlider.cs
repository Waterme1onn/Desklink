using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class BitrateSlider : Control
    {
        internal const int Maximum=80;
        internal int Value {get;private set;}
        int recommended;
        internal event Action<int> Committed;
        internal BitrateSlider()
        {
            DoubleBuffered=true;
            BackColor=Color.White;
            Cursor=Cursors.Hand;
            AccessibleRole=AccessibleRole.Slider;
            AccessibleName="串流码率";
            TabStop=true;
            Height=36;
        }
        internal void SetProfile(Profile mode,int value)
        {
            recommended=mode.Kbps/1000;
            SetValue(value);
        }
        void SetValue(int value)
        {
            Value=Math.Max(1,Math.Min(Maximum,value));
            AccessibleDescription=Value+" Mbps，默认 "+recommended+" Mbps";
            Invalidate();
        }
        int LeftEdge {get{return 62;}}
        int RightEdge {get{return Width-96;}}
        int Position(int value)
        {
            return LeftEdge+(int)Math.Round((RightEdge-LeftEdge)*(value-1.0)/(Maximum-1));
        }
        void Drag(int x)
        {
            if(RightEdge<=LeftEdge)return;
            SetValue(1+(int)Math.Round((x-LeftEdge)*(Maximum-1.0)/(RightEdge-LeftEdge)));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            Focus();
            if(Math.Abs(e.X-Position(recommended))<=4)SetValue(recommended);
            else Drag(e.X);
            Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(Capture && e.Button==MouseButtons.Left)Drag(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.Button==MouseButtons.Left && Committed!=null)Committed(Value);
        }
        protected override bool IsInputKey(Keys key)
        {
            return key==Keys.Left || key==Keys.Right || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if(e.KeyCode!=Keys.Left && e.KeyCode!=Keys.Right)return;
            SetValue(Value+(e.KeyCode==Keys.Left?-1:1));
            if(Committed!=null)Committed(Value);
            e.Handled=true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(RightEdge<=LeftEdge || recommended==0)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int knob=Position(Value),mark=Position(recommended);
            using(var track=new Pen(Theme.Border,4))
            using(var fill=new Pen(Theme.Accent,4))
            using(var outline=new Pen(Theme.Accent,2))
            using(var marker=new SolidBrush(Theme.AccentDark))
            using(var tick=new SolidBrush(Color.FromArgb(177,193,222)))
            using(var label=new Font("Microsoft YaHei UI",9.5f,FontStyle.Bold)) {
                track.StartCap=track.EndCap=fill.StartCap=fill.EndCap=LineCap.Round;
                g.DrawLine(track,LeftEdge,18,RightEdge,18);
                g.DrawLine(fill,LeftEdge,18,knob,18);
                for(int step=5;step<=Maximum;step+=5) {
                    int x=Position(step);
                    if(Math.Abs(x-mark)>5)g.FillEllipse(step<Value?Brushes.White:tick,x-2,16,4,4);
                }
                g.FillEllipse(Brushes.White,mark-6,12,12,12);
                g.FillEllipse(marker,mark-4,14,8,8);
                g.FillEllipse(Brushes.White,knob-7,11,14,14);
                g.DrawEllipse(outline,knob-7,11,14,14);
                if(Value==recommended)g.FillEllipse(marker,knob-4,14,8,8);
                TextRenderer.DrawText(g,"码率",label,new Point(0,7),Theme.Ink);
                TextRenderer.DrawText(g,Value+" Mbps",label,new Rectangle(RightEdge+8,6,87,24),Theme.AccentDark,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
            }
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
        }
    }
}
