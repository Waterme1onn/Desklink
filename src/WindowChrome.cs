using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class Desk
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        void EnableDrag(Control surface)
        {
            surface.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left || e.Clicks>1 || WindowState==FormWindowState.Maximized) return;
                ReleaseCapture(); SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);
            };
            surface.DoubleClick+=(s,e)=>ToggleMaximized();
        }
        void ToggleMaximized()
        {
            if(WindowState==FormWindowState.Maximized) WindowState=FormWindowState.Normal;
            else { MaximizedBounds=Screen.FromControl(this).WorkingArea; WindowState=FormWindowState.Maximized; }
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x0312 && m.WParam.ToInt32()==RestoreShortcut && displayRequested){
                if(noticeRequested){StopCover();return;}
                displayRevoked=true;ReleaseDisplay();RefreshSession();status.Text="已请求恢复本机显示，本次连接禁止再次关闭。";
                return;
            }
            base.WndProc(ref m);
            if(m.Msg!=0x84 || WindowState!=FormWindowState.Normal || m.Result!=new IntPtr(1)) return;
            int value=m.LParam.ToInt32();
            Point point=PointToClient(new Point((short)(value&65535),(short)(value>>16)));
            bool left=point.X<6,right=point.X>=ClientSize.Width-6,top=point.Y<6,bottom=point.Y>=ClientSize.Height-6;
            if(top) m.Result=new IntPtr(left?13:right?14:12);
            else if(bottom) m.Result=new IntPtr(left?16:right?17:15);
            else if(left || right) m.Result=new IntPtr(left?10:11);
        }
    }
}
