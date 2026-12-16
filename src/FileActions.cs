using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed partial class ExchangePanel
    {
        readonly Timer dragCheck=new Timer{Interval=48};
        bool pressed,fromVideo,picking,automatic,peerKnown,explicitPicker;
        Point startPoint;
        Rectangle startArea;
        DateTime lastHello;
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr handle,uint kind);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,System.Text.StringBuilder text,int size);
        static bool Explorer(IntPtr handle){
            var name=new System.Text.StringBuilder(128);
            GetClassName(handle,name,name.Capacity);
            return name.ToString()=="CabinetWClass" || name.ToString()=="ExploreWClass" ||
                name.ToString()=="WorkerW" || name.ToString()=="Progman";
        }
        void SyncDrag(){
            bool run=!Host && enabled && remoteEnabled;
            if(run==dragCheck.Enabled)return;
            pressed=false;dragCheck.Enabled=run;
            if(!run && surface!=null)surface.Close();
        }
        // The SDL window is owned by a separate process. Only place a drop
        // target above it for an Explorer drag that enters the visible picture.
        void TrackDrag(object sender,EventArgs args){
            if(!alive || picking || job!=null || (surface!=null && !automatic)){pressed=false;return;}
            bool down=(Control.MouseButtons&MouseButtons.Left)!=0;
            if(!down && !pressed)return;
            var point=Cursor.Position;
            try{
                if(!down){
                    pressed=false;dragCheck.Interval=48;
                    if(surface!=null)return; // Let OLE deliver DragDrop before the watch closes the surface.
                    if(!fromVideo || startArea.Contains(point) || ExplorerDrop.Picture(video,stream)!=startArea)return;
                    if(!Explorer(GetAncestor(WindowFromPoint(point),2)))return;
                    DownloadAt(ExplorerDrop.Map(startArea,startPoint),point);
                    return;
                }
                if(!pressed){
                    pressed=true;dragCheck.Interval=16;
                    startPoint=point;startArea=ExplorerDrop.Picture(video,stream);
                    var root=GetAncestor(WindowFromPoint(point),2);
                    fromVideo=startArea.Contains(point) && root==video;
                    if(!fromVideo && !Explorer(root))startArea=Rectangle.Empty;
                    return;
                }
                if(fromVideo || startArea.IsEmpty || surface!=null || !startArea.Contains(point))return;
                if(GetAncestor(WindowFromPoint(point),2)==video && !startArea.Contains(startPoint))
                    ShowSurface(true);
            }catch(Exception){pressed=false;Notice("无法识别拖放，请点文件按钮选择文件");}
        }
        void ShowSurface(bool auto){
            if(surface!=null || job!=null)return;
            automatic=auto;
            surface=new DropSurface(video,stream,auto);
            surface.Upload=(files,point)=>{if(enabled && remoteEnabled && job==null)Pack(NewId(),files,"f",point);};
            surface.Download=DownloadAt;
            surface.Notice=Notice;
            surface.FormClosed+=(s,e)=>{surface=null;automatic=false;Hide();};
            surface.Show();
            if(!auto)Notice("拖入或拖出文件 · Esc 取消");
        }
        sealed class PickerOwner:IWin32Window
        {
            public IntPtr Handle{get;private set;}
            internal PickerOwner(IntPtr handle){Handle=handle;}
        }
        IWin32Window OwnerWindow(){
            if(!Host)return new PickerOwner(video);
            Notice("请在被控电脑选择文件或保存位置");
            return this;
        }
        string SelectFolder(){
            using(var picker=new FolderBrowserDialog{Description="选择保存位置 · 可以选择已有文件的目录，同名自动加编号",ShowNewFolderButton=true}){
                if(picker.ShowDialog(OwnerWindow())!=DialogResult.OK)return null;
                TransferArchive.CheckPath(picker.SelectedPath);
                return picker.SelectedPath;
            }
        }
        string[] SelectFiles(){
            using(var picker=new OpenFileDialog{Title="选择要发送的文件",Multiselect=true,RestoreDirectory=true,CheckFileExists=true})
                return picker.ShowDialog(OwnerWindow())==DialogResult.OK?picker.FileNames:null;
        }
        void DownloadAt(string point,Point end){
            if(job!=null || !enabled || !remoteEnabled || picking)return;
            picking=true;
            try{
                string directory;
                try{directory=ExplorerDrop.Resolve(end,false)[0];TransferArchive.CheckPath(directory);}
                catch(Exception){directory=SelectFolder();}
                if(directory!=null && alive && enabled && job==null)RequestRemote(point,directory);
            }catch(Exception){Notice("请选择本地可写目录");}
            finally{picking=false;}
        }
        void ChooseTransfer(){
            if(picking)return;
            picking=true;
            try{
                using(var menu=new DeskDialog("文件传输","支持直接拖入和拖出。也可以手动选择文件和保存位置。",240,null,width:487)){
                    menu.TopMost=true;
                    var upload=DeskDialog.Action("发送到对方",true);
                    var download=DeskDialog.Action("从对方接收",false);
                    var drag=DeskDialog.Action("拖放模式",false);
                    var actions=new[]{upload,download,drag};
                    for(int i=0;i<3;i++){
                        actions[i].SetBounds(30+i*146,130,134,48);
                        menu.Controls.Add(actions[i]);
                    }
                    upload.DialogResult=DialogResult.Yes;
                    download.DialogResult=DialogResult.No;
                    drag.DialogResult=DialogResult.Retry;
                    var choice=menu.ShowDialog(OwnerWindow());
                    if(!alive || job!=null || !enabled || !remoteEnabled)return;
                    if(choice==DialogResult.Retry){ShowSurface(false);return;}
                    if(choice==DialogResult.Yes){
                        string[] paths=SelectFiles();
                        if(paths!=null && alive && job==null && enabled)Pack(NewId(),paths,"f","pick");
                    }else if(choice==DialogResult.No){
                        string dest=SelectFolder();
                        if(dest!=null && alive && job==null && enabled)RequestRemote("pick",dest);
                    }
                }
            }catch(Exception){Notice("无法打开选择窗口，请检查文件位置");}
            finally{picking=false;}
        }
        void PickSource(string id){
            if(picking){Send("cancel|"+id);return;}
            picking=true;
            try{
                var files=SelectFiles();
                if(files!=null && alive && enabled && job==null)Pack(id,files,"f","");
                else {Send("cancel|"+id);Hide();}
            }catch(Exception){Send("cancel|"+id);Notice("文件选择失败");}
            finally{picking=false;}
        }
        void PickDestination(Job current){
            if(job!=current || !alive)return;
            picking=true;
            try{
                var path=SelectFolder();
                if(current!=job || !alive)return;
                if(path==null){Abort("已取消接收");return;}
                current.Destination=path;
                StartReceiving(current,true);
            }catch(Exception){if(current==job)Abort("请选择本地可写目录");}
            finally{picking=false;}
        }
        void StartReceiving(Job current,bool file){
            current.Data=file?(Stream)Temp():new MemoryStream();
            Progress(current);Send("ack|"+current.Id+"|0");
        }
        void Hello(){
            Send("hello|"+Flags());
            lastHello=DateTime.UtcNow;
        }
    }
}
