using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DeskLink
{
    internal sealed class ApolloPairing : IDisposable
    {
        static readonly Uri Origin=new Uri("https://127.0.0.1:47990/");
        const string Account="dove-desk-local";
        // Apollo 0.4.6's list, view, launch, mouse and keyboard bits.
        const int DesktopPermissions=(7<<24)|(3<<11);
        readonly HttpClient client;
        readonly JavaScriptSerializer json=new JavaScriptSerializer();

        internal sealed class ClientInfo { public string uuid {get;set;} public string name {get;set;} public bool connected {get;set;} }
        sealed class Result { public bool status {get;set;} public ClientInfo[] named_certs {get;set;} }

        ApolloPairing(HttpMessageHandler handler)
        {
            client=new HttpClient(handler) {BaseAddress=Origin,Timeout=TimeSpan.FromSeconds(3)};
        }
        static byte[] Certificate()
        {
            string root=Availability.ApolloDirectory();
            if(root==null)throw new IOException("找不到 Apollo 服务位置。");
            return ReadCertificate(Path.Combine(root,"config","credentials","cacert.pem"));
        }
        internal static byte[] ReadCertificate(string path)
        {
            var pem=File.ReadAllText(path);
            var body=Regex.Match(pem,"-----BEGIN CERTIFICATE-----([A-Za-z0-9+/=\\s]+)-----END CERTIFICATE-----");
            if(!body.Success) throw new InvalidDataException("Apollo 本机证书格式无效。");
            return Convert.FromBase64String(body.Groups[1].Value);
        }
        internal static string RandomPin()
        {
            using(var rng=RandomNumberGenerator.Create()) {
                var bytes=new byte[2];
                for(;;) {rng.GetBytes(bytes);int value=BitConverter.ToUInt16(bytes,0);if(value<60000)return (value%10000).ToString("D4");}
            }
        }
        async Task<bool> Login(string password,CancellationToken ct,string name=Account)
        {
            using(var data=Body(new {username=name,password=password}))
            using(var response=await client.PostAsync("api/login",data,ct).ConfigureAwait(false))
                return response.IsSuccessStatusCode;
        }
        StringContent Body(object data) {return new StringContent(json.Serialize(data),Encoding.UTF8,"application/json");}
        async Task<Result> Request(string path,object data,CancellationToken ct)
        {
            using(var request=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,path)) {
                if(data!=null) request.Content=Body(data);
                using(var response=await client.SendAsync(request,ct).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    return json.Deserialize<Result>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }
        static WebRequestHandler LocalHandler()
        {
            var certificate=Certificate();
            var handler=new WebRequestHandler {AllowAutoRedirect=false,UseProxy=false,CookieContainer=new CookieContainer()};
            handler.ServerCertificateValidationCallback=(sender,cert,chain,errors)=>cert!=null && cert.GetRawCertData().SequenceEqual(certificate);
            return handler;
        }
        public static Task<ApolloPairing> Open(CancellationToken ct)
        {
            string saved=LocalSecrets.Get("apollo-existing");
            if(saved!=null) {
                var credentials=saved.Split(new[]{'\n'},2);
                if(credentials.Length==2)return Existing(credentials[0],credentials[1],ct);
            }
            return Open(LocalHandler(),()=>LocalSecrets.Get("apollo"),value=>LocalSecrets.Save("apollo",value),ct);
        }
        internal static async Task<ApolloPairing> Existing(string name,string password,CancellationToken ct)
        {
            var admin=new ApolloPairing(LocalHandler());
            try {
                if(await admin.Login(password,ct,name).ConfigureAwait(false))return admin;
                throw new InvalidOperationException("本机接入组件的用户名或密码不正确。");
            } catch {admin.Dispose();throw;}
        }
        internal async Task<ClientInfo[]> Connected(CancellationToken ct)
        {
            var result=await Request("api/clients/list",null,ct).ConfigureAwait(false);
            if(!result.status)throw new InvalidOperationException("暂时无法查询本机接入状态。");
            return (result.named_certs??new ClientInfo[0]).Where(c=>c.connected).ToArray();
        }
        internal async Task Disconnect(string id,CancellationToken ct)
        {
            if(!(await Request("api/clients/disconnect",new {uuid=id},ct).ConfigureAwait(false)).status)
                throw new InvalidOperationException("本机接入组件未确认断开，请检查会话是否已结束。");
        }
        internal static async Task<ApolloPairing> Open(HttpMessageHandler handler,Func<string> load,Action<string> save,CancellationToken ct)
        {
            var self=new ApolloPairing(handler);
            try {
                string password=load();
                if(password!=null && await self.Login(password,ct).ConfigureAwait(false)) return self;
                using(var current=await self.client.GetAsync("",ct).ConfigureAwait(false))
                    if(current.StatusCode!=HttpStatusCode.TemporaryRedirect || current.Headers.Location==null ||
                        current.Headers.Location.OriginalString!="/welcome") {
                        self.Dispose(); return null;
                    }
                if(password==null) {
                    var secret=new byte[32]; using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(secret);
                    password=Convert.ToBase64String(secret); save(password);
                }
                var changed=await self.Request("api/password",new {newUsername=Account,newPassword=password,confirmNewPassword=password},ct).ConfigureAwait(false);
                if(!changed.status || !await self.Login(password,ct).ConfigureAwait(false))
                    throw new InvalidOperationException("初始化 Apollo 接入未完成。");
                return self;
            } catch {self.Dispose();throw;}
        }
        internal async Task RevokeTemporary(CancellationToken ct)
        {
            var list=await Request("api/clients/list",null,ct).ConfigureAwait(false);
            if(!list.status)throw new InvalidOperationException("无法确认临时配对列表。");
            foreach(var item in list.named_certs??new ClientInfo[0]){
                if(!Regex.IsMatch(item.name??"","^Desklink Temporary [0-9a-f]{32}$"))continue;
                if(!(await Request("api/clients/unpair",new {uuid=item.uuid},ct).ConfigureAwait(false)).status)
                    throw new InvalidOperationException("临时配对清理失败，请检查此电脑的接入状态。");
            }
        }
        public async Task Complete(string pin,string requestId,CancellationToken ct,bool temporary=false)
        {
            if(!Regex.IsMatch(pin??"","^[0-9]{4}$") || !Regex.IsMatch(requestId??"","^[0-9a-f]{32}$"))
                throw new ArgumentException("配对请求格式错误。");
            string label=(temporary?"Desklink Temporary ":"Dove Desk ")+requestId;
            var initial=await Request("api/clients/list",null,ct).ConfigureAwait(false);
            var existing=(initial.named_certs??new ClientInfo[0]).Select(c=>c.uuid).ToArray();
            for(int i=0;i<55;i++) {
                if((await Request("api/pin",new {pin=pin,name=label},ct).ConfigureAwait(false)).status) {
                    for(int attempt=0;attempt<28;attempt++) {
                        var current=await Request("api/clients/list",null,ct).ConfigureAwait(false);
                        var entry=(current.named_certs??new ClientInfo[0]).SingleOrDefault(c=>c.name==label && !existing.Contains(c.uuid));
                        if(entry!=null) {
                            var changed=await Request("api/clients/update",new {uuid=entry.uuid,name=label,perm=DesktopPermissions,
                                allow_client_commands=false},ct).ConfigureAwait(false);
                            if(changed.status) return;
                            throw new InvalidOperationException("Apollo 未授予桌面和键鼠权限。");
                        }
                        await Task.Delay(220,ct).ConfigureAwait(false);
                    }
                    break;
                }
                await Task.Delay(260,ct).ConfigureAwait(false);
            }
            throw new TimeoutException("Apollo 首次配对超时。");
        }
        public void Dispose(){client.Dispose();}
    }
}
