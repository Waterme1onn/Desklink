using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace DeskLink
{
    internal static class ExplorerDrop
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int flags);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rectangle bounds);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point point);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

        internal static Rectangle Picture(IntPtr window,Size stream){
            Rectangle r;
            Point start=Point.Empty;
            if(IsIconic(window) || !GetClientRect(window,out r) || !ClientToScreen(window,ref start) || stream.Width<=0 || stream.Height<=0)
                return Rectangle.Empty;
            var scale=Math.Min(r.Width/(double)stream.Width,r.Height/(double)stream.Height);
            var w=(int)Math.Round(scale*stream.Width);
            var h=(int)Math.Round(scale*stream.Height);
            return new Rectangle(start.X+(r.Width-w)/2,start.Y+(r.Height-h)/2,w,h);
        }
        internal static string Map(Rectangle area,Point p){
            if(!area.Contains(p))throw new InvalidOperationException();
            return (p.X-area.Left)*100000L/area.Width+","+((p.Y-area.Top)*100000L/area.Height);
        }
        internal static Point Unmap(Rectangle area,string value){
            var parts=value.Split(',');
            int x=int.Parse(parts[0]),y=int.Parse(parts[1]);
            if(x<0 || y<0 || x>=100000 || y>=100000)throw new InvalidDataException();
            return new Point(area.Left+(int)Math.Round(area.Width*x/100000.0),area.Top+(int)Math.Round(area.Height*y/100000.0));
        }

        // Only a real Explorer folder view is a valid hit. Do not use a window
        // title, a path sent by the peer or the last foreground folder.
        internal static string[] Resolve(Point pt,bool source){
            var root=GetAncestor(WindowFromPoint(pt),2);
            if(root==IntPtr.Zero)throw new IOException();
            var node=AutomationElement.FromPoint(new System.Windows.Point(pt.X,pt.Y));
            string item=null;
            bool view=false;
            for(int i=0;i<18 && node!=null;i++,node=TreeWalker.RawViewWalker.GetParent(node)){
                var props=node.Current;
                if(props.ControlType==ControlType.ListItem || props.ControlType==ControlType.DataItem)item=props.Name;
                if(props.ClassName=="SHELLDLL_DefView" || props.ClassName=="UIItemsView"){view=true;break;}
            }
            if(!view || (source && String.IsNullOrEmpty(item)))throw new IOException();
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic windows=shell.Windows(),browser=null;
            foreach(dynamic b in windows){
                if(new IntPtr((long)b.HWND)==root){browser=b;break;}
            }
            bool desktop=browser==null;
            if(desktop){
                var type=AutomationElement.FromHandle(root).Current.ClassName;
                if(type!="WorkerW" && type!="Progman")throw new IOException();
                browser=Exchange.Desktop(windows);
            }
            dynamic doc=browser.Document;
            string folder=desktop?Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory):(string)doc.Folder.Self.Path;
            if(!Directory.Exists(folder))throw new IOException();
            if(String.IsNullOrEmpty(item))return new[]{folder};
            var matches=new System.Collections.Generic.List<string>();
            foreach(dynamic entry in doc.Folder.Items()){
                if(String.Equals(item,(string)entry.Name,StringComparison.OrdinalIgnoreCase))matches.Add((string)entry.Path);
            }
            if(matches.Count!=1)throw new IOException();
            var path=matches[0];
            if(!source){
                return new[]{Directory.Exists(path)?path:folder};
            }
            var selected=new System.Collections.Generic.List<string>();
            foreach(dynamic entry in doc.SelectedItems())selected.Add((string)entry.Path);
            return selected.Contains(path)?selected.ToArray():new[]{path};
        }
    }

    internal sealed class DropSurface:Form
    {
        internal Action<string[],string> Upload;
        internal Action<string,Point> Download;
        internal Action<string> Notice;
        readonly Timer watch=new Timer{Interval=180};
        Point? origin;
        readonly bool automatic;
        protected override bool ShowWithoutActivation{get{return automatic;}}
        internal DropSurface(IntPtr video,Size stream,bool auto){
            automatic=auto;
            ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            BackColor=Theme.Accent;Opacity=.075;TopMost=true;AllowDrop=true;
            Cursor=Cursors.Hand;KeyPreview=true;
            var area=ExplorerDrop.Picture(video,stream);
            Bounds=area;
            int released=0;
            watch.Tick+=(s,e)=>{if(ExplorerDrop.Picture(video,stream)!=area || (auto && (!area.Contains(Cursor.Position) || ((Control.MouseButtons&MouseButtons.Left)==0 && ++released>=2))))Close();};
            watch.Start();
            KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();};
            DragEnter+=(s,e)=>e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffect&DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
            DragDrop+=(s,e)=>{
                try{
                    var paths=(string[])e.Data.GetData(DataFormats.FileDrop);
                    var pos=ExplorerDrop.Map(area,new Point(e.X,e.Y));
                    Close();Upload(paths,pos);
                }catch(Exception){Notice("无法识别文件，请重新拖放");}
            };
            MouseDown+=(s,e)=>{
                if(e.Button==MouseButtons.Left){origin=Cursor.Position;Capture=true;}
                else Close();
            };
            MouseMove+=(s,e)=>{if(origin.HasValue)Cursor=area.Contains(Cursor.Position)?Cursors.Hand:Cursors.Cross;};
            MouseUp+=(s,e)=>{
                Capture=false;
                var end=Cursor.Position;
                if(!origin.HasValue || area.Contains(end)){Close();return;}
                try{
                    string pos=ExplorerDrop.Map(area,origin.Value);
                    Close();
                    Download(pos,end);
                }catch(Exception){Notice("无法识别拖动位置，请手动选择文件");}
            };
        }
        protected override void Dispose(bool disposing){if(disposing)watch.Dispose();base.Dispose(disposing);}
    }
}
