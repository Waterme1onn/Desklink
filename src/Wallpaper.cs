using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace DeskLink
{
    internal static class Wallpaper
    {
        // One fixed-size RGB565 thumbnail. No paths, screenshot pixels or file metadata on the wire.
        const int W=240,H=64,Bytes=W*H*2;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool SystemParametersInfo(uint action,uint size,StringBuilder result,uint flags);
        internal static string Read()
        {
            try{
                var path=new StringBuilder(1024);
                if(!SystemParametersInfo(0x73,1024,path,0))return null;
                string file=path.ToString();
                if(file.Length<4 || file[1]!=':' || new DriveInfo(Path.GetPathRoot(file)).DriveType!=DriveType.Fixed ||
                    !File.Exists(file) || new FileInfo(file).Length>32000000)return null;
                using(var source=Image.FromFile(file)){
                    if((long)source.Width*source.Height>50000000)return null;
                    return Pack(source);
                }
            }catch(Exception){return null;}
        }
        internal static string Pack(Image source)
        {
            using(var b=new Bitmap(W,H)){
                using(var g=Graphics.FromImage(b)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    float scale=Math.Max(W/(float)source.Width,H/(float)source.Height);
                    float w=source.Width*scale,h=source.Height*scale;
                    g.DrawImage(source,(W-w)/2,(H-h)/2,w,h);
                }
                byte[] data=new byte[Bytes];
                int n=0;
                for(int y=0;y<H;y++)for(int x=0;x<W;x++){
                    Color c=b.GetPixel(x,y);
                    int rgb=(c.R>>3)<<11 | (c.G>>2)<<5 | c.B>>3;
                    data[n++]=(byte)rgb;data[n++]=(byte)(rgb>>8);
                }
                return Convert.ToBase64String(data);
            }
        }
        internal static bool Valid(string value)
        {
            if(value==null || value.Length!=40960)return false;
            try{return Convert.FromBase64String(value).Length==Bytes;}catch(FormatException){return false;}
        }
        internal static Bitmap Decode(string value)
        {
            if(!Valid(value))return null;
            var data=Convert.FromBase64String(value);
            var b=new Bitmap(W,H,PixelFormat.Format16bppRgb565);
            var bits=b.LockBits(new Rectangle(0,0,W,H),ImageLockMode.WriteOnly,b.PixelFormat);
            try {Marshal.Copy(data,0,bits.Scan0,Bytes);}finally{b.UnlockBits(bits);}
            return b;
        }
    }
    internal sealed partial class Desk
    {
        string localWallpaper;
        bool loadingCover;
        async void ShareWallpaper(string session)
        {
            var sender=peer;
            try{
                var value=await Task.Run(()=>Wallpaper.Read());
                if(value!=null && !IsDisposed && sender!=null && sender==peer && hostBusy && peerVideo &&
                   peerSession==session && !ending && LocalSecrets.Get("share-cover")!="off")
                    sender.PairMessage("wallpaper",session,value);
            }catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
        }
        async void LoadCover()
        {
            if(loadingCover || localWallpaper!=null)return;
            loadingCover=true;
            try{
                localWallpaper=await Task.Run(()=>Wallpaper.Read())??"";
                if(!IsDisposed && user!=null && localWallpaper!="")ShowDevices(deviceRows);
            }finally{loadingCover=false;}
        }
    }
}
