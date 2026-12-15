using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class WindowShadow : Form
    {
        readonly Form owner;
        readonly int rounding;
        Size drawn;
        int radius;

        internal WindowShadow(Form owner,int rounding=0)
        {
            this.owner=owner;
            this.rounding=rounding;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get {
                var parameters=base.CreateParams;
                // Layered, mouse-transparent, excluded from Alt+Tab, and never activated.
                parameters.ExStyle|=0x080800A0;
                return parameters;
            }
        }
        internal void Attach()
        {
            owner.VisibleChanged+=Sync;
            owner.LocationChanged+=Sync;
            owner.SizeChanged+=Sync;
            Sync(owner,EventArgs.Empty);
        }
        void Sync(object sender,EventArgs e)
        {
            if(IsDisposed || owner.Disposing)return;
            if(!owner.Visible || owner.WindowState!=FormWindowState.Normal){Hide();return;}
            var bounds=owner.Bounds;
            int spread=16;
            using(var g=owner.CreateGraphics())spread=Math.Max(12,(int)Math.Round(16*g.DpiX/96));
            bounds.Inflate(spread,spread);
            if(!Visible)Show(owner);
            if(drawn!=bounds.Size || spread!=radius) {
                if(DrawShadow(bounds,spread)){drawn=bounds.Size;radius=spread;}
            } else {
                SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,0,0,0x0215);
            }
        }
        internal static int[] Pixels(int width,int height,int spread,int rounding=0)
        {
            var pixels=new int[width*height];
            var alpha=new int[spread*spread+1];
            for(int i=0;i<alpha.Length;i++){
                double amount=1-Math.Sqrt(i)/spread;
                alpha[i]=(int)Math.Round(44*amount*amount)<<24;
            }
            for(int y=0;y<height;y++){
                int dy=Math.Max(0,Math.Max(spread-1-y,y-(height-spread)));
                for(int x=0;x<width;x++) {
                    if(y>=spread+rounding && y<height-spread-rounding && x==spread)x=width-spread;
                    int dx=Math.Max(0,Math.Max(spread-1-x,x-(width-spread)));
                    int square=dx*dx+dy*dy;
                    if(rounding>0) {
                        double horizontal=Math.Max(0,Math.Abs(x+.5-width/2.0)-(width/2.0-spread-rounding));
                        double vertical=Math.Max(0,Math.Abs(y+.5-height/2.0)-(height/2.0-spread-rounding));
                        double distance=Math.Sqrt(horizontal*horizontal+vertical*vertical)-rounding;
                        if(distance<=0)continue;
                        square=(int)(distance*distance);
                    }
                    if(square<alpha.Length)pixels[y*width+x]=alpha[square];
                }
            }
            return pixels;
        }
        bool DrawShadow(Rectangle bounds,int spread)
        {
            var dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)return false;
            var header=new BitmapHeader {Size=40,Width=bounds.Width,Height=-bounds.Height,Planes=1,Bits=32};
            IntPtr data;
            var map=CreateDIBSection(dc,ref header,0,out data,IntPtr.Zero,0);
            if(map==IntPtr.Zero){DeleteDC(dc);return false;}
            var previous=SelectObject(dc,map);
            try {
                var pixels=Pixels(bounds.Width,bounds.Height,spread,rounding);
                Marshal.Copy(pixels,0,data,pixels.Length);
                var point=new Point(bounds.X,bounds.Y);
                var size=bounds.Size;
                var source=Point.Empty;
                var blend=new Blend {Opacity=255,AlphaFormat=1};
                return UpdateLayeredWindow(Handle,IntPtr.Zero,ref point,ref size,dc,ref source,0,ref blend,2);
            } finally {
                SelectObject(dc,previous);DeleteObject(map);DeleteDC(dc);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){
                owner.VisibleChanged-=Sync;owner.LocationChanged-=Sync;owner.SizeChanged-=Sync;
            }
            base.Dispose(disposing);
        }
        [StructLayout(LayoutKind.Sequential)] struct BitmapHeader
        {
            internal int Size,Width,Height;
            internal short Planes,Bits;
            internal int Compression,ImageSize,XResolution,YResolution,Colors,ImportantColors;
        }
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend
        {
            internal byte Operation,Flags,Opacity,AlphaFormat;
        }
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader header,int usage,out IntPtr bits,IntPtr section,int offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr handle);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dest,ref Point point,ref Size size,IntPtr sourceDc,ref Point source,int color,ref Blend blend,uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    }
}
