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
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint mods,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
        Placement before;
        int style;
        bool fullscreen,f11,escape;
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
        }
        void SetKey(Keys key,bool enable,ref bool registered)
        {
            if(enable==registered)return;
            if(enable)registered=RegisterHotKey(overlay.Handle,(int)key,0x4000,(uint)key);
            else {UnregisterHotKey(overlay.Handle,(int)key);registered=false;}
        }
        void ReleaseKeys()
        {
            SetKey(Keys.F11,false,ref f11);
            SetKey(Keys.Escape,false,ref escape);
        }
        void StopWatchingFocus()
        {
            if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);
            focusHook=IntPtr.Zero;
            ReleaseKeys();
            if(fullscreen && Streaming)RestoreFrame();
            fullscreen=false;
        }
        void RestoreFrame()
        {
            const int frame=0x00CF0000;
            SetWindowLongW(video,-16,(GetWindowLongW(video,-16)&~frame)|(style&frame));
            SetWindowPlacement(video,ref before);
            SetWindowPos(video,IntPtr.Zero,0,0,0,0,0x37);
        }
        internal void ToggleFullscreen()
        {
            if(!Streaming || IsIconic(video))return;
            if(fullscreen)RestoreFrame();
            else {
                before.length=Marshal.SizeOf(typeof(Placement));
                if(!GetWindowPlacement(video,ref before))return;
                var bounds=Screen.FromHandle(video).Bounds;
                style=GetWindowLongW(video,-16);
                // Remove overlapped-window chrome and maximized state, keeping SDL's own HWND.
                if(SetWindowLongW(video,-16,style & ~0x01CF0000)==0)return;
                if(!SetWindowPos(video,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x34)){
                    RestoreFrame();return;
                }
            }
            fullscreen=!fullscreen;
            overlay.Full.Text=fullscreen?"\uE73F":"\uE740";
            overlay.Full.AccessibleName=fullscreen?"退出全屏 (Esc)":"全屏 (F11)";
            SyncKeys();
            MoveOverlay();
        }
    }
}
