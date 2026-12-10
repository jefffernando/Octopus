using System.Text.Json;
namespace Octopus.Board;

public static class Rules
{
    public static object Save(Db db,string team,JsonElement b,bool preview)
    {
        var id=b.Str("id");if(id!="")db.Need("SELECT id FROM rules WHERE team=$0 AND id=$1",team,id);
        else id=Store.Id();
        var trigger=b.Choice("trigger","play","play","priority","schedule");
        var action=b.Choice("action","notify","notify","status","azureState","digest");
        if((trigger=="schedule")!=(action=="digest"))throw new Problem(400,"Para una programación, elegí resumen personal.");
        var value=b.Str("value",250);
        if(action=="status" && value is not ("open" or "active" or "blocked" or "done"))throw new Problem(400,"Elegí un estado válido.");
        if(action=="azureState" && value=="")throw new Problem(400,"Especificá el estado de Azure.");
        var r=new Row {["id"]=id,["team"]=team,["name"]=b.Required("name",100),["enabled"]=b.Num("enabled",0,1,1),
            ["trigger"]=trigger,["priority"]=b.Num("priority",0,3,0),["status"]=b.Choice("status","","","open","active","blocked","done"),
            ["action"]=action,["value"]=value,["hour"]=b.Num("hour",0,23,9),["days"]=b.Choice("days","weekdays","weekdays","daily")};
        if(preview){
            var tasks=db.Rows("SELECT * FROM tasks WHERE team=$0",team).Where(t=>Matches(r,t) && (trigger!="schedule" || t["owner"]!=null)).ToList();
            var recipients=trigger=="schedule"?db.Need("SELECT count(*) AS n FROM members WHERE team=$0",team).N("n"):
                tasks.Where(t=>t["owner"]!=null).Select(t=>t.S("owner")).Distinct().Count();
            return new {count=tasks.Count,recipients,examples=tasks.Take(5).Select(t=>t.S("title")),action,value,trigger};
        }
        db.Exec("""
            INSERT INTO rules VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,enabled=excluded.enabled,trigger=excluded.trigger,
                priority=excluded.priority,status=excluded.status,action=excluded.action,value=excluded.value,hour=excluded.hour,days=excluded.days
            """,id,team,r["name"],r["enabled"],trigger,r["priority"],r["status"],action,value,r["hour"],r["days"]);
        return new {id};
    }
    static bool Matches(Row r,Row t)=>(r.N("priority")==0||r.N("priority")==t.N("priority"))&&(r.S("status")==""||r.S("status")==t.S("status"));
    public static void Trigger(Db db,string team,string task,string kind,string execution)
    {
        var snapshot=db.Need("SELECT * FROM tasks WHERE id=$0",task);
        foreach(var r in db.Rows("SELECT * FROM rules WHERE team=$0 AND trigger=$1 AND enabled=1 ORDER BY rowid",team,kind)){
            if(!Matches(r,snapshot))continue;
            var detail=Apply(db,r,snapshot);
            db.Exec("INSERT INTO runs VALUES($0,$1,$2,$3,$4)",r.S("id"),execution,team,Store.Now,detail);
        }
    }
    static string Apply(Db db,Row r,Row t)
    {
        var id=t.S("id");var value=r.S("value");
        switch(r.S("action")){
            case "notify":
                if(t["owner"]==null)return "Sin responsable para avisar.";
                Board.Notify(db,t.S("team"),t.S("owner"),id,(value==""?r.S("name"):value)+" · "+t.S("title"));
                return "Aviso enviado a la bandeja personal.";
            case "status":
                if(db.Need("SELECT status FROM tasks WHERE id=$0",id).S("status")==value)return "La tarea ya tenía el estado indicado.";
                if(value!="active")Board.Stop(db,id);
                db.Exec("UPDATE tasks SET status=$1 WHERE id=$0",id,value);
                db.Exec("INSERT INTO events VALUES($0,$1,$2,$3,$4,$5)",Store.Id(),t.S("team"),id,r.S("id"),"status."+value,Store.Now);
                return "Estado de la tarea actualizado a "+value+".";
            case "azureState":
                if(db.One("""
                    SELECT 1 FROM publications p JOIN tasks t ON t.id=p.task JOIN teams g ON g.id=t.team
                    WHERE p.task=$0 AND p.state='linked' AND g.bindingApproved=1 AND p.org=g.org AND p.project=g.project
                    AND p.azureTeam=g.azureTeam AND p.area=g.area
                    """,id)==null)return "Tarea sin vínculo de Azure autorizado.";
                db.Exec("INSERT INTO transitions(id,task,state,status) VALUES($0,$1,$2,'pending')",Store.Id(),id,value);
                return "Cambio de estado de Azure en cola: "+value;
            default:throw new InvalidOperationException();
        }
    }
    public static void Schedule(Db db,DateTimeOffset utc)
    {
        foreach(var r in db.Rows("SELECT * FROM rules WHERE trigger='schedule' AND enabled=1 AND hour<=$0",utc.Hour)){
            if(r.S("days")=="weekdays" && utc.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)continue;
            var team=r.S("team");var key=utc.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            if(db.Exec("INSERT OR IGNORE INTO runs VALUES($0,$1,$2,$3,'')",r.S("id"),key,team,utc.ToUnixTimeSeconds())==0)continue;
            var tasks=db.Rows("SELECT * FROM tasks WHERE team=$0 AND owner IS NOT NULL ORDER BY priority,created",team).Where(t=>Matches(r,t)).ToLookup(t=>t.S("owner"));
            var people=db.Rows("SELECT uid FROM members WHERE team=$0",team);
            foreach(var p in people){
                var items=tasks[p.S("uid")].ToArray();
                var summary=items.Length==0?"Sin tareas para este resumen.":string.Join(" · ",items.Take(5).Select(t=>t.S("title")));
                Board.Notify(db,team,p.S("uid"),null,r.S("name")+" · "+items.Length+" tareas. "+summary);
            }
            db.Exec("UPDATE runs SET detail=$2 WHERE rule=$0 AND execution=$1",r.S("id"),key,"Resumen entregado a "+people.Count+" integrantes.");
        }
    }
}
