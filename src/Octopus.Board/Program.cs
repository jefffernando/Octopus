using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Octopus.Board;

var publishedAssets=Directory.Exists(Path.Combine(AppContext.BaseDirectory,"wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {Args=args,ContentRootPath=publishedAssets?AppContext.BaseDirectory:null});
builder.Logging.ClearProviders().AddConsole();
var data = Path.GetFullPath(Environment.GetEnvironmentVariable("OCTOPUS_DATA") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Octopus","Board"));
Directory.CreateDirectory(data);
if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(data,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
builder.Services.AddDataProtection().SetApplicationName("Octopus.Board").PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data,"keys")));
builder.Services.AddAuthentication("board").AddCookie("board",options=>{
    options.Cookie.Name="Octopus.Board"; options.Cookie.HttpOnly=true; options.Cookie.SameSite=SameSiteMode.Strict;
    options.Cookie.SecurePolicy=Environment.GetEnvironmentVariable("OCTOPUS_HTTPS")=="1"?CookieSecurePolicy.Always:CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan=TimeSpan.FromDays(7); options.SlidingExpiration=false;
    options.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;};
    options.Events.OnRedirectToAccessDenied=c=>{c.Response.StatusCode=403;return Task.CompletedTask;};
    options.Events.OnValidatePrincipal=c=>{
        var session=c.Principal?.FindFirstValue("sid");
        using var db=c.HttpContext.RequestServices.GetRequiredService<Store>().Open();
        if(db.One("SELECT 1 FROM sessions WHERE id=$0 AND expires>$1",session,Store.Now)==null)c.RejectPrincipal();
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o=>{
    o.RejectionStatusCode=429;
    o.AddPolicy("logins",c=>RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString()??"local",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(1)}));
});
builder.Services.AddSingleton(new Store(data));
builder.Services.AddSingleton(new PushService(data));
builder.Services.AddSingleton<Azure>();
builder.Services.AddHostedService<BoardWorker>();
builder.WebHost.ConfigureKestrel(k=>k.Limits.MaxRequestBodySize=64*1024);
var app=builder.Build();
Auth.Bootstrap(app.Services.GetRequiredService<Store>());
if(args.Contains("--reset-password")){Auth.Recover(app.Services.GetRequiredService<Store>());return;}
app.Use(async (c,next)=>{
    c.Response.Headers["X-Content-Type-Options"]="nosniff";
    c.Response.Headers["Referrer-Policy"]="same-origin";
    c.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    if(c.Request.Path.StartsWithSegments("/api")){
        c.Response.Headers.CacheControl="no-store";
        if(!HttpMethods.IsGet(c.Request.Method) && c.Request.Headers["X-Octopus"].ToString()!="board")
        {c.Response.StatusCode=403;return;}
    }
    try {await next();}
    catch(Problem e){c.Response.StatusCode=e.Status;await c.Response.WriteAsJsonAsync(new {error=e.Message});}
    catch(Microsoft.Data.Sqlite.SqliteException e) when(e.SqliteErrorCode==19){
        c.Response.StatusCode=409;await c.Response.WriteAsJsonAsync(new {error="El registro ya existe o está en uso."});
    }
});
app.UseDefaultFiles();app.UseStaticFiles();app.UseRateLimiter();app.UseAuthentication();app.UseAuthorization();
app.MapPost("/api/login",Auth.Login).RequireRateLimiting("logins");
app.MapPost("/api/activate",Auth.Activate).RequireRateLimiting("logins");
var api=app.MapGroup("/api").RequireAuthorization();
api.MapPost("/logout",Auth.Logout);
api.MapGet("/me",(HttpContext c,Store s)=>{
    using var db=s.Open();var uid=Auth.User(c);
    return new {user=db.Need("SELECT id,name,login,siteAdmin FROM users WHERE id=$0",uid),
        teams=db.Rows("SELECT t.id,t.name,m.role FROM teams t JOIN members m ON t.id=m.team WHERE m.uid=$0 ORDER BY t.name",uid)};
});
api.MapPost("/teams",(HttpContext c,Store s,JsonElement body)=>s.Write(db=>Board.CreateTeam(db,Auth.User(c),body)));
api.MapGet("/teams/{team}",(string team,HttpContext c,Store s)=>s.Write(db=>Board.View(db,team,Auth.User(c))));
api.MapPost("/teams/{team}/{command}",async (string team,string command,HttpContext c,Store s,Azure az,JsonElement body)=>{
    var uid=Auth.User(c);
    if(command=="sync")return Results.Ok(await az.Sync(s,team,uid,c.RequestAborted));
    var result=s.Write(db=>Board.Command(db,team,uid,command,body));
    return Results.Ok(result);
});
api.MapGet("/inbox",(HttpContext c,Store s)=>{
    using var db=s.Open();return db.Rows("SELECT i.*,t.name AS teamName FROM inbox i JOIN members m ON m.team=i.team AND m.uid=i.uid JOIN teams t ON t.id=i.team WHERE i.uid=$0 ORDER BY at DESC,i.rowid DESC LIMIT 150",Auth.User(c));
});
api.MapPost("/inbox/read",(HttpContext c,Store s,JsonElement b)=>s.Write(db=>db.Exec("UPDATE inbox SET seen=1 WHERE uid=$0 AND id=$1",Auth.User(c),b.Required("id"))));
api.MapGet("/push/key",(PushService p)=>new {key=p.PublicKey});
api.MapPost("/push/status",(HttpContext c,Store s,JsonElement b)=>{
    using var db=s.Open();return new {active=db.One("SELECT 1 FROM pushes WHERE endpoint=$0 AND uid=$1 AND session=$2",b.Required("endpoint",2048),Auth.User(c),Auth.Session(c))!=null};
});
api.MapPost("/push/subscribe",(HttpContext c,Store s,JsonElement b)=>s.Write(db=>PushService.Subscribe(db,c,b)));
api.MapPost("/push/unsubscribe",(HttpContext c,Store s)=>s.Write(db=>db.Exec("DELETE FROM pushes WHERE session=$0",Auth.Session(c))));
api.MapPost("/push/notices",(HttpContext c,Store s,JsonElement b)=>{
    using var db=s.Open();
    return db.Rows("""
        SELECT i.id,i.message,i.team,i.task FROM deliveries d JOIN pushes p ON p.endpoint=d.endpoint JOIN inbox i ON i.id=d.note
        JOIN members m ON m.team=i.team AND m.uid=p.uid
        WHERE p.endpoint=$0 AND p.session=$1 AND p.uid=$2 AND i.uid=p.uid AND d.displayed=0 AND i.seen=0
        ORDER BY i.at,i.rowid LIMIT 50
        """,b.Required("endpoint",2048),Auth.Session(c),Auth.User(c));
});
api.MapPost("/push/ack",(HttpContext c,Store s,JsonElement b)=>s.Write(db=>db.Exec("""
    UPDATE deliveries SET displayed=1 WHERE note=$0 AND endpoint=$1
    AND EXISTS(SELECT 1 FROM pushes p JOIN inbox i ON i.id=$0 JOIN members m ON m.team=i.team AND m.uid=i.uid
        WHERE p.endpoint=$1 AND p.uid=i.uid AND p.uid=$2 AND p.session=$3)
    """,b.Required("id"),b.Required("endpoint",2048),Auth.User(c),Auth.Session(c))));
app.Run();
