using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;

namespace WordStudyDesktop;

sealed class LocalStateException(string message) : Exception(message);
sealed class ApiFailure(int status,int retryAfter,string message,string code="") : Exception(message){
    internal int Status=status,RetryAfter=retryAfter;
    internal string ErrorCode=code;
}

// Public notices and releases share a client with the local record location.
sealed class PublicClient : IDisposable
{
    internal const string ServiceUrl="https://api.wordstudyasst.com";
    readonly HttpClient http;
    internal string AccountDirectory {get;}
    internal string OwnerKey=>Path.GetFileName(AccountDirectory);
    internal string Description=>"本地使用";
    internal PublicClient(string root,HttpMessageHandler? handler=null){
        AccountDirectory=ExistingProfile(root);
        Directory.CreateDirectory(AccountDirectory);
        http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(15)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("WordStudyDesktop/"+typeof(PublicClient).Assembly.GetName().Version!.ToString(3));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }
    static string ExistingProfile(string root){
        // Reuse the last local record directory without restoring or sending its token.
        try{
            var session=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"cloud-session.json")))!;
            var account=JsonNode.Parse(SessionProtection.Transform(Convert.FromBase64String(session["account"]!.ToString()),true))!;
            string name=account["username"]!.ToString();
            string owner=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name))).ToLowerInvariant();
            var folder=Path.Combine(root,"accounts",owner);
            if(Directory.Exists(folder))return folder;
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException or NullReferenceException or InvalidOperationException or CryptographicException){}
        return Path.Combine(root,"accounts","local");
    }
    internal async Task<JsonObject> Get(string route,CancellationToken cancellation){
        if(route is not ("/v1/desktop/notices" or "/v1/notices" or "/v1/desktop/releases/latest"))
            throw new ArgumentException("仅支持公告和更新查询");
        using var response=await http.GetAsync(ServiceUrl+route,cancellation);
        if(!response.IsSuccessStatusCode)throw new ApiFailure((int)response.StatusCode,0,"公告或更新服务暂不可用");
        string text=await response.Content.ReadAsStringAsync(cancellation);
        return JsonNode.Parse(text)!.AsObject();
    }
    public void Dispose()=>http.Dispose();
}

static class SessionProtection
{
    [StructLayout(LayoutKind.Sequential)]struct Blob{internal int Length;internal IntPtr Data;}
    [DllImport("crypt32.dll",SetLastError=true)]static extern bool CryptProtectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32.dll",SetLastError=true)]static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr memory);
    internal static byte[] Transform(byte[] bytes,bool decrypt=false)
    {
        var input=new Blob{Length=bytes.Length,Data=Marshal.AllocHGlobal(bytes.Length)};
        try{
            Marshal.Copy(bytes,0,input.Data,bytes.Length);
            bool success=decrypt?CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out var output):CryptProtectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
            if(!success)throw new IOException("旧版记录位置无法读取");
            try{var result=new byte[output.Length];Marshal.Copy(output.Data,result,0,result.Length);return result;}finally{LocalFree(output.Data);}
        }finally{Marshal.FreeHGlobal(input.Data);}
    }
}
