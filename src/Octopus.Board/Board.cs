using System.Text.Json;

namespace Octopus.Board;

public static class Board
{
    public static Row Access(Db db,string team,string uid,bool admin=false)
    {
        var m=db.One("SELECT * FROM members WHERE team=$0 AND uid=$1",team,uid)??throw new Problem(403,"No tenés acceso a este equipo.");
        if(admin && m.S("role")!="admin")throw new Problem(403,"Se necesita el rol de administrador del equipo.");
        return m;
    }
    public static object CreateTeam(Db db,string uid,JsonElement b)
    {
        if(db.Need("SELECT siteAdmin FROM users WHERE id=$0",uid).N("siteAdmin")==0)throw new Problem(403,"Se necesita un administrador de la instancia.");
        var id=Store.Id();db.Exec("INSERT INTO teams(id,name) VALUES($0,$1)",id,b.Required("name",100));
        db.Exec("INSERT INTO members(team,uid,role) VALUES($0,$1,'admin')",id,uid);
        db.Exec("INSERT INTO sprints(id,team,name) VALUES($0,$1,$2)",Store.Id(),id,b.Str("sprint",120,"Trabajo continuo"));
        return new {id};
    }
    public static object View(Db db,string team,string uid)
    {
        var member=Access(db,team,uid);
        return new {team=db.Need("SELECT * FROM teams WHERE id=$0",team),role=member.S("role"),now=Store.Now,
            members=db.Rows("SELECT u.id,u.name,u.login,m.role,m.azure FROM members m JOIN users u ON u.id=m.uid WHERE team=$0 ORDER BY u.name",team),
            sprints=db.Rows("SELECT id,name,path FROM sprints WHERE team=$0 ORDER BY rowid DESC",team),
            tasks=db.Rows("""
                SELECT t.*,p.state AS publication,p.workId,p.detail AS publicationDetail,p.org AS remoteOrg,p.project AS remoteProject,
                    (SELECT COALESCE(SUM(COALESCE(f.stop,$1)-f.start),0) FROM focus f WHERE f.task=t.id) AS seconds,
                    (SELECT start FROM focus f WHERE f.task=t.id AND stop IS NULL) AS started
                FROM tasks t LEFT JOIN publications p ON p.task=t.id WHERE t.team=$0 ORDER BY t.priority,t.created,t.rowid
                """,team,Store.Now),
            intervals=db.Rows("SELECT f.* FROM focus f JOIN tasks t ON t.id=f.task WHERE t.team=$0 AND (f.stop IS NULL OR f.stop>=$1) ORDER BY start DESC",team,DateTimeOffset.UtcNow.Date.AddDays(-29).Subtract(DateTime.UnixEpoch).TotalSeconds),
            events=db.Rows("SELECT id,task,kind,at FROM events WHERE team=$0 AND at>=$1 ORDER BY at DESC,rowid DESC",team,DateTimeOffset.UtcNow.Date.AddDays(-29).Subtract(DateTime.UnixEpoch).TotalSeconds),
            rules=db.Rows("SELECT * FROM rules WHERE team=$0 ORDER BY rowid",team),
            history=db.Rows("SELECT r.*,q.name FROM runs r LEFT JOIN rules q ON r.rule=q.id WHERE r.team=$0 ORDER BY r.at DESC,r.rowid DESC LIMIT 100",team),
            transitions=db.Rows("SELECT x.* FROM transitions x JOIN tasks t ON t.id=x.task WHERE t.team=$0 ORDER BY x.rowid DESC LIMIT 50",team)};
    }
    public static object Command(Db db,string team,string uid,string command,JsonElement b)
    {
        if(b.ValueKind!=JsonValueKind.Object)throw new Problem(400,"Se esperaba un objeto.");
        Access(db,team,uid,command is "settings" or "member" or "remove-member" or "sprint" or "rule" or "preview" or "remove-rule" or "retry");
        switch(command){
            case "settings":
                return Settings(db,team,uid,b);
            case "member":return Auth.Member(db,team,b);
            case "remove-member":return Auth.Remove(db,team,b.Required("id"));
            case "sprint":
                var sprint=Store.Id();db.Exec("INSERT INTO sprints VALUES($0,$1,$2,$3)",sprint,team,b.Required("name",120),b.Str("path",300));return new {id=sprint};
            case "rule":case "preview":return Rules.Save(db,team,b,command=="preview");
            case "remove-rule":return new {removed=db.Exec("DELETE FROM rules WHERE team=$0 AND id=$1",team,b.Required("id"))};
            case "retry":return Azure.Retry(db,team,b.Required("id"));
        }
        if(command is not ("create" or "edit" or "play" or "pause" or "publish"))throw new Problem(404,"Operación desconocida.");
        var op=b.Required("op",100);
        var fingerprint=Store.Hash(command+"|"+string.Join("|",b.EnumerateObject().OrderBy(x=>x.Name,StringComparer.Ordinal).Select(x=>JsonSerializer.Serialize(x.Name)+":"+x.Value.GetRawText())));
        var prior=db.One("SELECT * FROM operations WHERE team=$0 AND actor=$1 AND op=$2",team,uid,op);
        if(prior!=null){
            if(prior.S("fingerprint")!=fingerprint)throw new Problem(409,"La operación ya se utilizó con otros datos.");
            return JsonSerializer.Deserialize<JsonElement>(prior.S("result"));
        }
        var task=command=="create"?Create(db,team,uid,b):Change(db,team,uid,command,b);
        var result=new {id=task,revision=db.Need("SELECT revision FROM tasks WHERE id=$0",task).N("revision")};
        db.Exec("INSERT INTO operations VALUES($0,$1,$2,$3,$4)",team,uid,op,fingerprint,JsonSerializer.Serialize(result));
        return result;
    }
    static object Settings(Db db,string team,string uid,JsonElement b)
    {
        var current=db.Need("SELECT * FROM teams WHERE id=$0",team);
        var amber=b.Num("amber",1,8760,(int)current.N("amber"));var red=b.Num("red",2,17520,(int)current.N("red"));
        if(red<=amber)throw new Problem(400,"El límite crítico debe superar al de atención.");
        var org=b.Str("org",250,current.S("org")).TrimEnd('/');
        var project=b.Str("project",200,current.S("project"));var azureTeam=b.Str("azureTeam",200,current.S("azureTeam"));var area=b.Str("area",300,current.S("area"));
        var changed=org!=current.S("org")||project!=current.S("project")||azureTeam!=current.S("azureTeam")||area!=current.S("area");
        var siteAdmin=db.Need("SELECT siteAdmin FROM users WHERE id=$0",uid).N("siteAdmin")==1;
        if(changed && !siteAdmin)throw new Problem(403,"El destino de Azure lo autoriza el administrador de la instancia.");
        if(org!="" && !Azure.ValidOrg(org))throw new Problem(400,"Usá https://dev.azure.com/organización.");
        if(changed && db.One("""
            SELECT 1 FROM publications p JOIN tasks t ON t.id=p.task WHERE t.team=$0 AND p.state='working' AND p.expires>=$1
            UNION ALL SELECT 1 FROM transitions x JOIN tasks t ON t.id=x.task WHERE t.team=$0 AND x.status='working'
            AND CAST(x.detail AS INTEGER)>=$2 LIMIT 1
            """,team,Store.Now,Store.Now-180)!=null)throw new Problem(409,"Hay una operación de Azure en curso. Volvé a guardar cuando termine.");
        var approved=current.N("bindingApproved");
        if(siteAdmin && (changed||b.TryGetProperty("org",out _)))approved=org!="" && project!="" && azureTeam!="" && area!=""?1:0;
        db.Exec("UPDATE teams SET amber=$1,red=$2,capacity=$3,ordering=$4,org=$5,project=$6,azureTeam=$7,area=$8,bindingApproved=$9 WHERE id=$0",
            team,amber,red,b.Num("capacity",1,15,(int)current.N("capacity")),b.Choice("ordering",current.S("ordering"),"priority","age"),org,project,azureTeam,area,approved);
        return new {ok=true};
    }
    static object? Owner(Db db,string team,string value)
    {
        if(value=="")return null;
        if(db.One("SELECT 1 FROM members WHERE team=$0 AND uid=$1",team,value)==null)throw new Problem(400,"El responsable debe integrar el equipo.");
        return value;
    }
    static string Sprint(Db db,string team,string id)=>db.Need("SELECT id FROM sprints WHERE team=$0 AND id=$1",team,id).S("id");
    static string Create(Db db,string team,string uid,JsonElement b)
    {
        var id=Store.Id();var owner=Owner(db,team,b.Str("owner"));
        var mode=b.Choice("destination","local","local","azure");
        db.Exec("INSERT INTO tasks(id,team,sprint,title,owner,priority,estimate,status,created,changed) VALUES($0,$1,$2,$3,$4,$5,$6,'open',$7,$7)",
            id,team,Sprint(db,team,b.Required("sprint")),b.Required("title",250),owner,b.Num("priority",1,3,2),b.Num("estimate",1,40000,60),Store.Now);
        Event(db,team,id,uid,"created");
        if(owner is string assignee)Notify(db,team,assignee,id,"Te asignaron «"+b.Str("title",250)+"».");
        if(mode=="azure")Azure.Queue(db,team,id);
        return id;
    }
    static string Change(Db db,string team,string uid,string command,JsonElement b)
    {
        var id=b.Required("id");var t=db.Need("SELECT * FROM tasks WHERE team=$0 AND id=$1",team,id);
        if(b.Num("revision",1,int.MaxValue,0)!=t.N("revision"))throw new Problem(409,"La tarea cambió. Actualizá el tablero antes de guardar.");
        if(command=="publish")Azure.Queue(db,team,id);
        if(command=="edit"){
            var owner=Owner(db,team,b.Str("owner",200,t.S("owner")));
            var status=b.Choice("status",t.S("status"),"open","active","blocked","done");
            var priority=b.Num("priority",1,3,(int)t.N("priority"));
            if(!Equals(owner,t["owner"]) || status is "blocked" or "done" or "open" && status!=t.S("status"))
                Stop(db,id);
            var title=b.Str("title",250,t.S("title"));
            if(title=="")throw new Problem(400,"Falta el título.");
            db.Exec("UPDATE tasks SET title=$1,owner=$2,priority=$3,estimate=$4,status=$5,reason=$6,sprint=$7 WHERE id=$0",
                id,title,owner,priority,b.Num("estimate",1,40000,(int)t.N("estimate")),status,b.Str("reason",400,t.S("reason")),Sprint(db,team,b.Str("sprint",200,t.S("sprint"))));
            if(!Equals(owner,t["owner"]) && owner is string assignee)Notify(db,team,assignee,id,"Te asignaron «"+title+"».");
            if(b.Choice("destination","local","local","azure")=="azure")Azure.Queue(db,team,id);
            if(t.S("status")!=status)Event(db,team,id,uid,"status."+status);
            if(t.N("priority")!=priority)Event(db,team,id,uid,"priority");
        }
        if(command is "play" or "pause"){
            if(t.S("owner")!=uid)throw new Problem(403,"El foco lo controla la persona asignada.");
            if(command=="play"){
                if(t.S("status") is "blocked" or "done")throw new Problem(409,"La tarea debe estar disponible para iniciar el foco.");
                var old=db.One("SELECT task FROM focus WHERE uid=$0 AND stop IS NULL",uid);
                if(old?.S("task")==id)throw new Problem(409,"El foco ya está activo.");
                if(old!=null){
                    var previous=old.S("task");Stop(db,previous);
                    db.Exec("UPDATE tasks SET revision=revision+1,changed=$1 WHERE id=$0",previous,Store.Now);
                    Event(db,db.Need("SELECT team FROM tasks WHERE id=$0",previous).S("team"),previous,uid,"pause");
                }
                db.Exec("INSERT INTO focus(id,task,uid,start) VALUES($0,$1,$2,$3)",Store.Id(),id,uid,Store.Now);
            }else if(Stop(db,id)==0)throw new Problem(409,"La tarea no está en foco.");
        }
        db.Exec("UPDATE tasks SET revision=revision+1,changed=$1 WHERE id=$0",id,Store.Now);
        Event(db,team,id,uid,command);
        return id;
    }
    public static int Stop(Db db,string id)=>db.Exec("UPDATE focus SET stop=MAX(start,$1) WHERE task=$0 AND stop IS NULL",id,Store.Now);
    static void Event(Db db,string team,string task,string uid,string kind)
    {
        var id=Store.Id();
        db.Exec("INSERT INTO events VALUES($0,$1,$2,$3,$4,$5)",id,team,task,uid,kind,Store.Now);
        if(kind is "play" or "priority")Rules.Trigger(db,team,task,kind,id);
    }
    public static void Notify(Db db,string team,string uid,string? task,string message)
    {
        var id=Store.Id();db.Exec("INSERT INTO inbox(id,team,uid,task,message,at) VALUES($0,$1,$2,$3,$4,$5)",id,team,uid,task,message,Store.Now);
        db.Exec("""
            INSERT INTO deliveries(note,endpoint) SELECT $0,p.endpoint FROM pushes p JOIN sessions s ON s.id=p.session
            WHERE p.uid=$1 AND s.expires>$2
            """,id,uid,Store.Now);
    }
}
