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
        internal static string Read(bool hd)
        {
            try{
                var path=new StringBuilder(1024);
                if(!SystemParametersInfo(0x73,1024,path,0))return null;
                string file=path.ToString();
                if(file.Length<4 || file[1]!=':' || new DriveInfo(Path.GetPathRoot(file)).DriveType!=DriveType.Fixed ||
                    !File.Exists(file) || new FileInfo(file).Length>32000000)return null;
                using(var source=Image.FromFile(file)){
                    if((long)source.Width*source.Height>50000000)return null;
                    return hd?PackHD(source):Pack(source);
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
        internal static string PackHD(Image source)
        {
            const int width=1268,height=338;
            using(var image=new Bitmap(width,height,PixelFormat.Format24bppRgb)){
                using(var g=Graphics.FromImage(image)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    float scale=Math.Max(width/(float)source.Width,height/(float)source.Height);
                    float w=source.Width*scale,h=source.Height*scale;
                    g.DrawImage(source,(width-w)/2,(height-h)/2,w,h);
                }
                var codec=Array.Find(ImageCodecInfo.GetImageEncoders(),x=>x.FormatID==ImageFormat.Jpeg.Guid);
                using(var buffer=new MemoryStream())
                using(var options=new EncoderParameters(1)){
                    options.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,90L);
                    image.Save(buffer,codec,options);
                    return "HD:"+Convert.ToBase64String(buffer.ToArray());
                }
            }
        }
        static Bitmap OpenHD(string value)
        {
            if(value.Length>800000)return null;
            try{
                using(var stream=new MemoryStream(Convert.FromBase64String(value.Substring(3))))
                using(var image=Image.FromStream(stream,false,false)){
                    if(image.RawFormat.Guid!=ImageFormat.Jpeg.Guid || image.Width!=1268 || image.Height!=338)return null;
                    return new Bitmap(image);
                }
            }catch(ArgumentException){return null;}catch(FormatException){return null;}catch(OutOfMemoryException){return null;}
        }
        internal static bool Valid(string value)
        {
            if(value!=null && value.StartsWith("HD:"))using(var image=OpenHD(value))return image!=null;
            if(value==null || value.Length!=40960)return false;
            try{return Convert.FromBase64String(value).Length==Bytes;}catch(FormatException){return false;}
        }
        internal static Bitmap Decode(string value)
        {
            if(value!=null && value.StartsWith("HD:"))return OpenHD(value);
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
        async void ShareWallpaper(string session)
        {
            var sender=peer;
            try{
                bool hd=peerVersion!=null && peerVersion>=new Version(0,3,6);
                var value=await Task.Run(()=>Wallpaper.Read(hd));
                if(value!=null && !IsDisposed && sender!=null && sender==peer && hostBusy && peerVideo &&
                   peerSession==session && !ending && LocalSecrets.Get("share-cover")!="off")
                    sender.PairMessage("wallpaper",session,value);
            }catch(Exception error){System.Diagnostics.Debug.WriteLine(error.Message);}
        }
    }
}
