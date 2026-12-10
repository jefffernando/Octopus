using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Octopus.Board;

public static class Auth
{
    static readonly PasswordHasher<string> Hasher=new();
    static readonly string Dummy=Hasher.HashPassword("dummy",Store.Id());
    public static string User(HttpContext c)=>c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    public static string Session(HttpContext c)=>c.User.FindFirstValue("sid")!;
    public static void Bootstrap(Store store)
    {
        store.Write(db=>{
            if(db.One("SELECT 1 FROM users WHERE siteAdmin=1")!=null)return 0;
            var login=Environment.GetEnvironmentVariable("OCTOPUS_ADMIN_LOGIN")?.Trim();
            var password=Environment.GetEnvironmentVariable("OCTOPUS_ADMIN_PASSWORD");
            if(string.IsNullOrWhiteSpace(login)||login.Length>140||password is null || password.Length<12 || password.Length>256)
                throw new InvalidOperationException("Para la primera ejecución, definí OCTOPUS_ADMIN_LOGIN y OCTOPUS_ADMIN_PASSWORD (12–256 caracteres).");
            return db.Exec("INSERT INTO users(id,login,name,password,siteAdmin) VALUES($0,$1,$2,$3,1)",
                Store.Id(),login,Environment.GetEnvironmentVariable("OCTOPUS_ADMIN_NAME")??login,Hasher.HashPassword(login,password));
        });
    }
    static string Password(JsonElement b)
    {
        if(!b.TryGetProperty("password",out var p) || p.ValueKind!=JsonValueKind.String || p.GetString()!.Length>256)
            throw new Problem(400,"Contraseña inválida.");
        return p.GetString()!;
    }
    public static async Task<IResult> Login(HttpContext c,Store s,JsonElement b)
    {
        var login=b.Required("login",140); var password=Password(b);
        using var db=s.Open(); var row=db.One("SELECT id,password FROM users WHERE login=$0",login);
        var verified=Hasher.VerifyHashedPassword(login,row?["password"] as string??Dummy,password);
        if(row?["password"] is null || verified==PasswordVerificationResult.Failed)throw new Problem(401,"Usuario o contraseña incorrectos.");
        return await SignIn(c,s,row.S("id"));
    }
    public static async Task<IResult> Activate(HttpContext c,Store s,JsonElement b)
    {
        var password=Password(b);if(password.Length<12)throw new Problem(400,"Usá al menos 12 caracteres.");
        var code=Store.Hash(b.Required("code",128));var login=b.Required("login",140);
        var uid=s.Write(db=>{
            var row=db.One("SELECT i.uid FROM invitations i JOIN users u ON u.id=i.uid WHERE hash=$0 AND expires>$1 AND u.password IS NULL AND u.login=$2",code,Store.Now,login)
                    ??throw new Problem(400,"La invitación es inválida o venció.");
            db.Exec("UPDATE users SET password=$1 WHERE id=$0",row.S("uid"),Hasher.HashPassword(login,password));
            db.Exec("DELETE FROM invitations WHERE uid=$0",row.S("uid"));return row.S("uid");
        });
        return await SignIn(c,s,uid);
    }
    static async Task<IResult> SignIn(HttpContext c,Store s,string uid)
    {
        var sid=Store.Id();
        s.Write(db=>{
            if(c.User.Identity?.IsAuthenticated==true)db.Exec("DELETE FROM sessions WHERE id=$0",Session(c));
            db.Exec("DELETE FROM sessions WHERE expires<=$0",Store.Now);
            return db.Exec("INSERT INTO sessions VALUES($0,$1,$2)",sid,uid,Store.Now+604800);
        });
        await c.SignInAsync("board",new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,uid),new Claim("sid",sid)],"board")),
            new AuthenticationProperties{IsPersistent=true,ExpiresUtc=DateTimeOffset.UtcNow.AddDays(7)});
        return Results.Ok(new {id=uid});
    }
    public static async Task<IResult> Logout(HttpContext c,Store s)
    {
        s.Write(db=>db.Exec("DELETE FROM sessions WHERE id=$0",Session(c)));
        await c.SignOutAsync("board");return Results.NoContent();
    }
    public static void Recover(Store s)
    {
        var login=Environment.GetEnvironmentVariable("OCTOPUS_RECOVERY_LOGIN");
        var password=Environment.GetEnvironmentVariable("OCTOPUS_RECOVERY_PASSWORD");
        if(string.IsNullOrWhiteSpace(login)||password is null||password.Length is <12 or >256)
            throw new InvalidOperationException("Definí OCTOPUS_RECOVERY_LOGIN y OCTOPUS_RECOVERY_PASSWORD (12–256 caracteres).");
        s.Write(db=>{
            var id=db.Need("SELECT id FROM users WHERE login=$0",login).S("id");
            db.Exec("DELETE FROM invitations WHERE uid=$0",id);
            db.Exec("DELETE FROM sessions WHERE uid=$0",id);
            return db.Exec("UPDATE users SET password=$1 WHERE id=$0",id,Hasher.HashPassword(login,password));
        });
    }
    public static object Remove(Db db,string team,string id)
    {
        var member=db.Need("SELECT role FROM members WHERE team=$0 AND uid=$1",team,id);
        if(member.S("role")=="admin" && db.Need("SELECT count(*) AS n FROM members WHERE team=$0 AND role='admin'",team).N("n")<=1)
            throw new Problem(409,"El equipo necesita al menos un administrador.");
        db.Exec("UPDATE focus SET stop=MAX(start,$2) WHERE uid=$0 AND stop IS NULL AND task IN (SELECT id FROM tasks WHERE team=$1)",id,team,Store.Now);
        db.Exec("UPDATE tasks SET owner=NULL,revision=revision+1,changed=$2 WHERE team=$0 AND owner=$1",team,id,Store.Now);
        db.Exec("DELETE FROM deliveries WHERE note IN (SELECT id FROM inbox WHERE team=$0 AND uid=$1)",team,id);
        db.Exec("DELETE FROM members WHERE team=$0 AND uid=$1",team,id);
        return new {ok=true};
    }
    public static object Member(Db db,string team,JsonElement b)
    {
        var login=b.Required("login",140);var name=b.Required("name",100);
        var role=b.Choice("role","member","admin","member");
        var azure=b.Str("azure",180);
        var user=db.One("SELECT * FROM users WHERE login=$0",login);
        var mapped=azure==""?null:db.One("SELECT u.* FROM users u JOIN members m ON m.uid=u.id WHERE team=$0 AND azure=$1 COLLATE NOCASE",team,azure);
        if(mapped!=null && mapped["login"]!=null && mapped.S("id")!=user?.S("id"))throw new Problem(409,"La identidad de Azure ya pertenece a otro usuario.");
        if(mapped!=null && user!=null && mapped.S("id")!=user.S("id")){
            // Claim a read-only imported lane for an existing account without changing its credentials.
            var old=mapped.S("id");var account=user.S("id");
            foreach(var task in db.Rows("SELECT id,title FROM tasks WHERE team=$0 AND owner=$1",team,old))
                Board.Notify(db,team,account,task.S("id"),"Te asignaron «"+task.S("title")+"».");
            db.Exec("UPDATE tasks SET owner=$2,revision=revision+1,changed=$3 WHERE team=$0 AND owner=$1",team,old,account,Store.Now);
            db.Exec("DELETE FROM members WHERE team=$0 AND uid=$1",team,old);
        }
        user??=mapped;
        var id=user?.S("id")??Store.Id();
        if(user is null)db.Exec("INSERT INTO users(id,login,name) VALUES($0,$1,$2)",id,login,name);
        else if(user["login"] is null)db.Exec("UPDATE users SET login=$1,name=$2 WHERE id=$0",id,login,name);
        if(user!=null && user["password"]==null && db.One("SELECT 1 FROM members WHERE uid=$0 AND team<>$1",id,team)!=null)
            throw new Problem(409,"La cuenta pendiente debe activarse antes de sumarse a otro equipo.");
        var prior=db.One("SELECT role FROM members WHERE team=$0 AND uid=$1",team,id);
        if(prior?.S("role")=="admin" && role!="admin" && db.Need("SELECT count(*) AS n FROM members WHERE team=$0 AND role='admin'",team).N("n")==1)
            throw new Problem(409,"El equipo necesita al menos un administrador.");
        db.Exec("""
            INSERT INTO members VALUES($0,$1,$2,$3) ON CONFLICT(team,uid) DO UPDATE SET role=excluded.role,azure=excluded.azure
            """,team,id,role,azure);
        // A team administrator may issue activation only for a pending account owned by that team.
        if(user?["password"]!=null || db.One("SELECT 1 FROM members WHERE uid=$0 AND team<>$1",id,team)!=null)return new {id};
        var code=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        db.Exec("DELETE FROM invitations WHERE uid=$0",id);
        db.Exec("INSERT INTO invitations VALUES($0,$1,$2)",Store.Hash(code),id,Store.Now+86400);
        return new {id,code};
    }
}
