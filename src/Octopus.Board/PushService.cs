using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Octopus.Board;

// RFC 8292 VAPID with an empty RFC 8030 signal. Personal content is fetched by the signed-in service worker.
public sealed class PushService
{
    static readonly HttpClient DefaultHttp=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(10)};
    readonly HttpClient http;
    readonly ECParameters privateKey;
    sealed record StoredKey(byte[] X,byte[] Y,byte[] D);
    readonly string subject;
    public string PublicKey {get;}
    static string B64(byte[] data)=>Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
    public PushService(string directory,HttpClient? transport=null)
    {
        http=transport??DefaultHttp;
        var path=Path.Combine(directory,"vapid-p256.json");
        if(!File.Exists(path)){
            using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var temporary=Path.Combine(directory,"vapid-"+Store.Id()+".tmp");
            var material=key.ExportParameters(true);
            File.WriteAllText(temporary,JsonSerializer.Serialize(new StoredKey(material.Q.X!,material.Q.Y!,material.D!)));
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(temporary,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            try{File.Move(temporary,path);}catch(IOException) when(File.Exists(path)){File.Delete(temporary);}
        }
        var saved=JsonSerializer.Deserialize<StoredKey>(File.ReadAllText(path))!;
        privateKey=new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=new ECPoint{X=saved.X,Y=saved.Y},D=saved.D};
        PublicKey=B64([4,..saved.X,..saved.Y]);
        subject=Environment.GetEnvironmentVariable("OCTOPUS_PUSH_SUBJECT")??"mailto:admin@localhost";
    }
    public static bool ValidEndpoint(string endpoint)
    {
        if(!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||uri.Fragment!=""||uri.AbsolutePath=="/")return false;
        var h=uri.IdnHost.ToLowerInvariant();
        return h is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com"
            || h.EndsWith(".push.services.mozilla.com",StringComparison.Ordinal) || h.EndsWith(".push.apple.com",StringComparison.Ordinal)
            || h.EndsWith(".notify.windows.com",StringComparison.Ordinal);
    }
    public static object Subscribe(Db db,HttpContext c,JsonElement b)
    {
        var endpoint=b.Required("endpoint",2048);
        if(!ValidEndpoint(endpoint))throw new Problem(400,"Este proveedor de Web Push no está admitido.");
        var uid=Auth.User(c);var sid=Auth.Session(c);
        var old=db.One("SELECT uid,session FROM pushes WHERE endpoint=$0",endpoint);
        if(old!=null && old.S("uid")!=uid)throw new Problem(409,"Renová la suscripción de este navegador.");
        db.Exec("INSERT INTO pushes VALUES($0,$1,$2) ON CONFLICT(endpoint) DO UPDATE SET session=excluded.session",endpoint,uid,sid);
        return new {ok=true};
    }
    string Token(Uri endpoint)
    {
        var header=B64(Encoding.UTF8.GetBytes("""{"typ":"JWT","alg":"ES256"}"""));
        var payload=B64(JsonSerializer.SerializeToUtf8Bytes(new {aud=endpoint.GetLeftPart(UriPartial.Authority),exp=Store.Now+3600,sub=subject}));
        var input=header+"."+payload;
        using var key=ECDsa.Create(privateKey);
        return input+"."+B64(key.SignData(Encoding.ASCII.GetBytes(input),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }
    public async Task<bool> Process(Store s,CancellationToken ct)
    {
        var job=s.Write(db=>{
            var j=db.One("""
                SELECT d.* FROM deliveries d JOIN pushes p ON p.endpoint=d.endpoint JOIN sessions a ON a.id=p.session
                JOIN inbox i ON i.id=d.note JOIN members m ON m.uid=i.uid AND m.team=i.team
                WHERE i.uid=p.uid AND a.expires>$0 AND d.state IN ('pending','sending') AND d.due<=$0 ORDER BY i.at LIMIT 1
                """,Store.Now);
            if(j!=null)db.Exec("UPDATE deliveries SET state='sending',tries=tries+1,due=$2 WHERE note=$0 AND endpoint=$1",j.S("note"),j.S("endpoint"),Store.Now+60);
            return j;
        });
        if(job==null)return false;
        var endpoint=job.S("endpoint");var note=job.S("note");
        try{
            var uri=new Uri(endpoint);
            using var req=new HttpRequestMessage(HttpMethod.Post,uri){Content=new ByteArrayContent([])};
            req.Headers.TryAddWithoutValidation("TTL","3600");
            req.Headers.TryAddWithoutValidation("Authorization","vapid t="+Token(uri)+", k="+PublicKey);
            using var response=await http.SendAsync(req,ct);
            if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                s.Write(db=>db.Exec("DELETE FROM pushes WHERE endpoint=$0",endpoint));
            else if(response.IsSuccessStatusCode)
                s.Write(db=>db.Exec("UPDATE deliveries SET state='sent' WHERE note=$0 AND endpoint=$1",note,endpoint));
            else Retry();
        }catch(HttpRequestException){Retry();}catch(TaskCanceledException){Retry();}
        return true;
        void Retry()=>s.Write(db=>db.Exec("UPDATE deliveries SET state=$2,due=$3 WHERE note=$0 AND endpoint=$1",
            note,endpoint,job.N("tries")>=3?"failed":"pending",Store.Now+(job.N("tries")+1)*60));
    }
}
public sealed class BoardWorker(Store s,Azure azure,PushService push,ILogger<BoardWorker> log): BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct)=>Task.WhenAll(
        Loop(()=>azure.Process(s,ct),ct),Loop(()=>azure.Transition(s,ct),ct),Loop(()=>push.Process(s,ct),ct),
        Loop(()=>{s.Write(db=>{Rules.Schedule(db,DateTimeOffset.UtcNow);return 0;});return Task.FromResult(false);},ct,15));
    async Task Loop(Func<Task<bool>> work,CancellationToken ct,int delay=2)
    {
        while(!ct.IsCancellationRequested){
            try{if(await work())continue;}catch(Exception e) when(!ct.IsCancellationRequested){log.LogError(e,"La tarea de fondo se reintentará.");}
            await Task.Delay(TimeSpan.FromSeconds(delay),ct);
        }
    }
}
