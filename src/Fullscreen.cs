using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class RemoteWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Placement {
            public int length,flags,show;
            public Point min,max;
            public Rect normal;
        }
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr window,ref Placement pos);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr window,ref Placement pos);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window,int index);
        [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr window,int index,int value);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint mods,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
        Placement before;
        int style;
        const int Chrome=0x00CF0000,Popup=unchecked((int)0x80000000);
        Rectangle display;
        Timer settle;
        int checks;
        bool fullscreen,f11,escape,overlayKey;
        IntPtr focusHook;
        WindowEvent focusChanged;
        void WatchFocus()
        {
            focusChanged=(hook,evt,w,obj,child,thread,time)=>SyncKeys();
            focusHook=SetWinEventHook(3,3,IntPtr.Zero,focusChanged,0,0,0);
            SyncKeys();
        }
        void SyncKeys()
        {
            bool active=focusHook!=IntPtr.Zero && Streaming && GetForegroundWindow()==video;
            SetKey(Keys.F11,active,ref f11);
            SetKey(Keys.Escape,active && fullscreen,ref escape);
            SetKey(Keys.H,active,ref overlayKey);
        }
        void SetKey(Keys key,bool enable,ref bool registered)
        {
            if(enable==registered)return;
            if(enable)registered=RegisterHotKey(overlay.Handle,(int)key,key==Keys.H?0x4003u:0x4000u,(uint)key);
            else {UnregisterHotKey(overlay.Handle,(int)key);registered=false;}
        }
        void ReleaseKeys()
        {
            SetKey(Keys.F11,false,ref f11);
            SetKey(Keys.Escape,false,ref escape);
            SetKey(Keys.H,false,ref overlayKey);
        }
        void StopWatchingFocus()
        {
            StopChecks();
            if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);
            focusHook=IntPtr.Zero;
            ReleaseKeys();
            if(fullscreen && Streaming)RestoreFrame();
            fullscreen=false;
        }
        void RestoreFrame()
        {
            const int frame=Chrome|Popup;
            SetWindowLongW(video,-16,(GetWindowLongW(video,-16)&~frame)|(style&frame));
            SetWindowPlacement(video,ref before);
            SetWindowPos(video,IntPtr.Zero,0,0,0,0,0x37);
        }
        void StopChecks()
        {
            if(settle==null)return;
            settle.Dispose();settle=null;
        }
        bool CoversDisplay()
        {
            Rect r;
            Point origin=Point.Empty;
            return (GetWindowLongW(video,-16)&Chrome)==0 && GetClientRect(video,out r)
                && ClientToScreen(video,ref origin) && origin==display.Location
                && r.Right==display.Width && r.Bottom==display.Height;
        }
        bool ApplyFrame()
        {
            // Leaving maximized implicitly during resize makes SDL restore its caption.
            // Let the player process the restore first, preserving the original placement.
            const int maximized=0x01000000;
            if((GetWindowLongW(video,-16)&maximized)!=0)ShowWindow(video,9);
            int current=GetWindowLongW(video,-16);
            if(SetWindowLongW(video,-16,(current & ~(Chrome|maximized))|Popup)==0)return false;
            return SetWindowPos(video,IntPtr.Zero,display.X,display.Y,display.Width,display.Height,0x434);
        }
        void CheckFrame(object sender,EventArgs args)
        {
            if(sender!=settle || !Streaming || IsIconic(video)){if(sender==settle)StopChecks();return;}
            if(!fullscreen){
                // SDL can reapply its borderless style in response to a queued resize.
                // Repair only the frame so a drag already in progress keeps its position.
                const int frame=Chrome|Popup;
                int current=GetWindowLongW(video,-16);
                if((current&frame)!=(style&frame)){
                    SetWindowLongW(video,-16,(current&~frame)|(style&frame));
                    SetWindowPos(video,IntPtr.Zero,0,0,0,0,0x37);
                    MoveOverlay();
                }
            }
            else if(!CoversDisplay()){
                if(checks>=3 || !ApplyFrame()){ToggleFullscreen();return;}
                MoveOverlay();
            }
            if(++checks>=4)StopChecks();
            else settle.Interval*=2;
        }
        internal void ToggleFullscreen()
        {
            if(!Streaming || IsIconic(video))return;
            StopChecks();
            overlay.CancelDrag();
            if(fullscreen)RestoreFrame();
            else {
                before.length=Marshal.SizeOf(typeof(Placement));
                if(!GetWindowPlacement(video,ref before))return;
                display=Screen.FromHandle(video).Bounds;
                style=GetWindowLongW(video,-16);
                if(!ApplyFrame()){RestoreFrame();return;}
            }
            checks=0;
            settle=new Timer {Interval=65};
            settle.Tick+=CheckFrame;
            settle.Start();
            fullscreen=!fullscreen;
            overlay.Full.Text=fullscreen?"\uE73F":"\uE740";
            overlay.Full.AccessibleName=fullscreen?"退出全屏 (Esc)":"全屏 (F11)";
            SyncKeys();
            MoveOverlay();
        }
    }
}
