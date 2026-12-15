using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskLink
{
    internal sealed class StreamControls : Panel
    {
        readonly DeskPicker screen=new DeskPicker(),size=new DeskPicker(),fps=new DeskPicker(),preset=new DeskPicker();
        readonly string[] resolutions={"跟随主控屏幕","720p","1080p","2K · 1440p","4K · 2160p"};
        readonly string[] rates={"30 FPS","60 FPS","90 FPS","120 FPS"};
        readonly string[] modes={"普通桌面","虚拟屏"};
        readonly string[] names=new string[Profile.All.Length];
        readonly Dictionary<string,int> drafts=new Dictionary<string,int>();
        readonly string preference;
        readonly Size monitor;
        readonly Label hint;
        internal readonly BitrateSlider Rate=new BitrateSlider();
        internal Profile Selected;
        bool changing;
        internal event Action<Profile> Changed;
        internal StreamControls(int width,Profile mode,string key,Size display,bool allowVirtual=true)
        {
            Width=width;Height=224;BackColor=Color.White;
            preference=key;monitor=display;
            for(int i=0;i<names.Length;i++)names[i]=Profile.All[i].Label.Split('·')[0].Trim();
            int third=(width-24)/3;
            AddPicker(screen,"显示模式",0,third,modes);
            AddPicker(size,"分辨率",third+12,third,resolutions);
            AddPicker(fps,"帧率",2*(third+12),third,rates);
            screen.Enabled=allowVirtual;
            preset.Choices(names);
            preset.SetBounds(0,83,third,38);
            Controls.Add(preset);
            hint=DeskDialog.Copy("",third+13,82,width-third-14,46,9,false);
            hint.TextAlign=ContentAlignment.MiddleLeft;Controls.Add(hint);
            Rate.SetBounds(0,140,width,36);Controls.Add(Rate);
            Controls.Add(DeskDialog.Copy("深蓝点为推荐码率，点击恢复。手动值按分辨率和帧率分别保存。",0,185,width,30,9,false));
            Set(mode);
            screen.TextChanged+=(s,e)=>{if(!changing)Pick(screen.Text==modes[1]?0:Math.Max(0,Array.IndexOf(resolutions,size.Text)));};
            size.TextChanged+=(s,e)=>{if(!changing)Pick(Array.IndexOf(resolutions,size.Text));};
            fps.TextChanged+=(s,e)=>{if(!changing)Pick(Array.IndexOf(resolutions,size.Text));};
            preset.TextChanged+=(s,e)=>{
                int i=Array.IndexOf(names,preset.Text);
                if(!changing && i>=0)Choose(Profile.Create(Profile.All[i].Resolution,Profile.All[i].Fps,screen.Text==modes[1],monitor));
            };
        }
        void AddPicker(DeskPicker picker,string label,int x,int width,string[] items)
        {
            Controls.Add(DeskDialog.Copy(label,x,0,width,22,9,true));
            picker.SetBounds(x,25,width,41);picker.Choices(items);picker.AccessibleName=label;Controls.Add(picker);
        }
        void Pick(int n)
        {
            if(n>=0)Choose(Profile.Create(Profile.Sizes[n],Profile.Rates[Array.IndexOf(rates,fps.Text)],screen.Text==modes[1],monitor));
        }
        void Choose(Profile p)
        {
            drafts[Selected.RateKey(preference)]=Rate.Value;
            Set(p);
            if(Changed!=null)Changed(p);
        }
        internal void Set(Profile p)
        {
            changing=true;Selected=p;
            screen.SelectItem(modes[p.Virtual?1:0]);
            size.SelectItem(resolutions[p.Follow?0:Array.IndexOf(Profile.Sizes,p.Resolution)]);
            fps.SelectItem(rates[Array.IndexOf(Profile.Rates,p.Fps)]);
            int i=Array.FindIndex(Profile.All,a=>a.Fps==p.Fps && a.Resolution==p.Resolution);
            preset.SelectItem(i<0 || p.Follow?"快捷预设":names[i]);
            hint.Text=p.Resolution.Replace("x","×")+"  ·  推荐 "+p.Kbps/1000+" Mbps"+(p.Virtual?"\n需对方支持虚拟显示器":"");
            int draft;
            Rate.SetProfile(p,drafts.TryGetValue(p.RateKey(preference),out draft)?draft:p.Rate(preference));
            changing=false;
        }
        internal void Reload(Profile p){drafts.Clear();Set(p);}
    }

    internal sealed partial class Desk
    {
        StreamControls defaults;
        void RefreshProfiles(){defaults.Reload(profile);}
        void BuildQuality()
        {
            var card=new DeskCard {Width=667,Height=319,Margin=new Padding(0,0,0,12)};
            card.Controls.Add(DeskDialog.Copy("默认画质",21,16,623,24,12,true));
            card.Controls.Add(DeskDialog.Copy("适用于同账号和局域网连接。已有单独设置的设备优先使用其自身配置。",21,45,624,23,9,false));
            defaults=new StreamControls(624,profile,null,Screen.PrimaryScreen.Bounds.Size){Location=new Point(21,80)};
            defaults.Changed+=p=>{
                try{LocalSecrets.Save("stream-profile",p.PreferenceKey);profile=p;}
                catch(Exception error){RefreshProfiles();status.Text=error.GetBaseException().Message;}
            };
            defaults.Rate.Committed+=value=>{
                try{LocalSecrets.Save(profile.RateKey(null),value.ToString());}
                catch(Exception error){RefreshProfiles();status.Text=error.GetBaseException().Message;}
            };
            card.Controls.Add(defaults);
            streamPage.Controls.Add(card);
            streamPage.Controls.SetChildIndex(card,1);
        }
        Task DeviceQuality(Device device,long uid)
        {
            string key="stream-profile-"+uid+"-"+device.id;
            var selected=Profile.Restore(LocalSecrets.Get(key),profile).ForScreen(Screen.FromControl(this).Bounds.Size);
            using(var dlg=new DeskDialog("串流设置",device.name+"  ·  只对这台设备生效",426,null,width:607)){
                var editor=new StreamControls(545,selected,key,Screen.FromControl(this).Bounds.Size){Location=new Point(30,113)};
                dlg.Controls.Add(editor);
                var save=DeskDialog.Action("保存",true);save.DialogResult=DialogResult.OK;dlg.Actions(save);
                var reset=DeskDialog.Action("跟随全局",false);reset.Location=new Point(30,save.Top);reset.DialogResult=DialogResult.Retry;dlg.Controls.Add(reset);
                var result=dlg.ShowDialog(this);
                if(result==DialogResult.OK){
                    LocalSecrets.Save(key,editor.Selected.PreferenceKey);
                    LocalSecrets.Save(editor.Selected.RateKey(key),editor.Rate.Value.ToString());
                    status.Text="已保存此设备画质，下次连接时生效。";
                }else if(result==DialogResult.Retry){
                    LocalSecrets.Clear(key);
                    status.Text="此设备将跟随全局串流设置。";
                }
            }
            return Task.FromResult(0);
        }
    }
}
