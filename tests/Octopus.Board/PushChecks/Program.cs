using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Octopus.Board;

var directory=Directory.CreateTempSubdirectory("octopus-push-");
try{
    var store=new Store(directory.FullName);
    var handler=new Capture();
    using var transport=new HttpClient(handler);
    var push=new PushService(directory.FullName,transport);
    var endpoint="https://fcm.googleapis.com/fcm/send/offline-verification";
    store.Write(db=>{
        db.Exec("INSERT INTO users(id,name) VALUES('a','Ana'),('b','Bruno')");
        db.Exec("INSERT INTO teams(id,name) VALUES('t','Equipo')");
        db.Exec("INSERT INTO members(team,uid,role) VALUES('t','a','member'),('t','b','member')");
        db.Exec("INSERT INTO sessions VALUES('s','a',$0)",Store.Now+3600);
        db.Exec("INSERT INTO pushes VALUES($0,'a','s')",endpoint);
        Board.Notify(db,"t","b",null,"Aviso de Bruno");
        Board.Notify(db,"t","a",null,"Aviso de Ana");return 0;
    });
    handler.Status=HttpStatusCode.ServiceUnavailable;
    Check(await push.Process(store,default),"Expected a pending delivery.");
    using(var db=store.Open()){
        Check(db.Need("SELECT count(*) AS n FROM inbox").N("n")==2,"Push failure lost inbox content.");
        Check(db.Need("SELECT count(*) AS n FROM deliveries").N("n")==1,"Delivered to an unrelated recipient.");
        Check(db.Need("SELECT state FROM deliveries").S("state")=="pending","Missing retry after temporary failure.");
    }
    store.Write(db=>db.Exec("UPDATE deliveries SET due=0"));
    handler.Status=HttpStatusCode.Created;
    await push.Process(store,default);
    Check(handler.Auth.StartsWith("vapid t="),"Missing RFC 8292 VAPID authorization.");
    var pair=handler.Auth[8..].Split(", k=");var jwt=pair[0].Split('.');
    Check(pair[1]==push.PublicKey,"Incorrect public key header.");
    var q=Decode(pair[1]);Check(q.Length==65 && q[0]==4,"Invalid uncompressed key format.");
    using var key=ECDsa.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=new ECPoint{X=q[1..33],Y=q[33..65]}});
    Check(key.VerifyData(Encoding.ASCII.GetBytes(jwt[0]+"."+jwt[1]),Decode(jwt[2]),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation),"Invalid VAPID signature.");
    var claims=JsonSerializer.Deserialize<JsonElement>(Decode(jwt[1]));
    Check(claims.GetProperty("aud").GetString()=="https://fcm.googleapis.com" && claims.GetProperty("exp").GetInt64()>Store.Now,"Invalid VAPID claims.");
    Check(new PushService(directory.FullName,transport).PublicKey==push.PublicKey,"Lost VAPID identity on restart.");
    handler.Status=HttpStatusCode.Gone;
    store.Write(db=>{Board.Notify(db,"t","a",null,"Otra asignación");return 0;});
    await push.Process(store,default);
    using(var db=store.Open())Check(db.One("SELECT 1 FROM pushes")==null && db.Need("SELECT count(*) AS n FROM inbox").N("n")==3,"Expired subscription damaged inbox.");
    Console.WriteLine("PASS offline Web Push signing, recipient isolation, retry, expired endpoint, durable inbox/key");
}finally{SqliteConnection.ClearAllPools();directory.Delete(true);}
static byte[] Decode(string s)=>Convert.FromBase64String(s.Replace('-','+').Replace('_','/')+new string('=',(4-s.Length%4)%4));
static void Check(bool ok,string error){if(!ok)throw new InvalidOperationException(error);}
sealed class Capture:HttpMessageHandler
{
    public HttpStatusCode Status {get;set;}
    public string Auth {get;private set;}="";
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
    {
        if(request.Method!=HttpMethod.Post || request.Content?.Headers.ContentLength!=0)throw new InvalidOperationException("Expected an empty push signal.");
        Auth=request.Headers.GetValues("Authorization").Single();
        return Task.FromResult(new HttpResponseMessage(Status));
    }
}
