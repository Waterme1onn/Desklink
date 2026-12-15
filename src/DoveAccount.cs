using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DeskLink
{
    internal sealed class DoveUser
    {
        public long uid { get; set; }
        public string username { get; set; }
        public string createdAt { get; set; }
    }
    internal sealed class Device
    {
        public string id { get; set; } public string name { get; set; } public string address { get; set; }
        public override string ToString() { return name + "   ·   " + address; }
    }
    internal sealed class Reply { public DoveUser user { get; set; } public string error { get; set; } public Device[] devices { get; set; } }
    internal sealed class DoveAccount : IDisposable
    {
        readonly Uri origin;
        readonly HttpClient http;
        readonly CookieContainer cookies = new CookieContainer();
        public DoveAccount() : this(new Uri("https://dove.best/")) {}
        internal DoveAccount(Uri url)
        {
            if (url.AbsoluteUri != "https://dove.best/" && !(url.IsLoopback && url.Scheme == "http"))
                throw new ArgumentException("账号服务地址无效。");
            origin = url;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false,
                CookieContainer = cookies, UseProxy = !url.IsLoopback }) { Timeout = TimeSpan.FromSeconds(12) };
        }
        internal string SessionCookie()
        {
            var found = cookies.GetCookies(origin)["__Host-dove_account"];
            if (found == null || !System.Text.RegularExpressions.Regex.IsMatch(found.Value, "^[a-f0-9]{64}$"))
                throw new InvalidOperationException("请重新登录以开启异地接入。");
            return found.Value;
        }
        internal void RestoreCookie(string token)
        {
            if(origin.AbsoluteUri!="https://dove.best/" || !System.Text.RegularExpressions.Regex.IsMatch(token??"","^[a-f0-9]{64}$"))
                throw new InvalidOperationException("本机登录信息无效。");
            cookies.Add(origin,new Cookie("__Host-dove_account",token,"/"){Secure=true,HttpOnly=true});
        }
        async Task<Reply> Request(string action, object body)
        {
            var serializer = new JavaScriptSerializer();
            using (var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post,
                new Uri(origin, "api/account/" + action)))
            {
                if (body != null)
                {
                    req.Headers.Add("Origin", origin.GetLeftPart(UriPartial.Authority));
                    req.Content = new StringContent(serializer.Serialize(body), Encoding.UTF8, "application/json");
                }
                using (var res = await http.SendAsync(req).ConfigureAwait(false))
                {
                    var reply = serializer.Deserialize<Reply>(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (!res.IsSuccessStatusCode || reply == null)
                        throw new InvalidOperationException(reply == null || String.IsNullOrEmpty(reply.error) ? "账号服务暂时不可用。" : reply.error);
                    return reply;
                }
            }
        }
        public async Task<DoveUser> Login(string name, string password)
        {
            var login = (await Request("login", new {username = name, password = password}).ConfigureAwait(false)).user;
            var current = await Session().ConfigureAwait(false);
            if (login == null || current == null || current.uid <= 0 || login.uid != current.uid)
                throw new InvalidOperationException("登录会话未建立。");
            return current;
        }
        public async Task<DoveUser> Session() { return (await Request("session", null).ConfigureAwait(false)).user; }
        public Task Logout() { return Request("logout", new {}); }
        public Task RequestUpdate(string device,string target)
        {
            return Request("desk-signal?device="+Uri.EscapeDataString(device)+"&update="+Uri.EscapeDataString(target),new {});
        }
        public async Task<Device[]> Devices(object change = null)
        {
            var reply = await Request("desk-devices", change).ConfigureAwait(false);
            if (reply.devices == null) throw new InvalidOperationException("设备目录接口未就绪。");
            return reply.devices;
        }
        public void Dispose() { http.Dispose(); }
    }
}
