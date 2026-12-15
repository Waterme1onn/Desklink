using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DeskLink
{
    internal sealed class AccountSnapshot
    {
        public DoveUser account {get;set;}
        public Device[] devices {get;set;}
        public string localId {get;set;}
        public string sessionProof {get;set;}
    }
    internal sealed partial class Desk
    {
        const string StartupViewKey="startup-view";
        bool restoringView;
        AccountSnapshot startupView;

        void LoadStartupView()
        {
            var token=LocalSecrets.Get("session");
            if(token==null)return;
            restoringView=true;
            try {
                var saved=LocalSecrets.Get(StartupViewKey);
                if(saved!=null) {
                    var snapshot=new JavaScriptSerializer().Deserialize<AccountSnapshot>(saved);
                    if(snapshot!=null && snapshot.account!=null && snapshot.account.uid>0 && snapshot.devices!=null &&
                        snapshot.sessionProof==SessionProof(token))
                        startupView=snapshot;
                }
            } catch(Exception error) {Debug.WriteLine(error.Message);}
            ShowDevices(startupView==null?new Device[0]:startupView.devices,startupView==null?null:startupView.localId);
            RefreshSession();
        }
        void UpdateDeviceCatalog(Device[] devices)
        {
            string localId=LocalId();
            ShowDevices(devices,localId);
            try {
                var snapshot=new AccountSnapshot {account=user,devices=devices,localId=localId,sessionProof=SessionProof(accounts.SessionCookie())};
                LocalSecrets.Save(StartupViewKey,new JavaScriptSerializer().Serialize(snapshot));
            } catch(Exception error) {Debug.WriteLine(error.Message);}
        }
        static string SessionProof(string token)
        {
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(token)));
        }
        void ClearStartupView()
        {
            startupView=null;restoringView=false;
            try {LocalSecrets.Clear(StartupViewKey);}
            catch(Exception error){Debug.WriteLine(error.Message);}
        }
    }
}
