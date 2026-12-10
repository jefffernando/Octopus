using System.Text.Json;

namespace Octopus.Board;

public sealed partial class Azure
{
    static async Task<List<JsonElement>> ReadTeamTasks(Row cfg,JsonElement[] sprints,CancellationToken ct)
    {
        var items=new List<JsonElement>();
        var paths=sprints.Select(s=>Get(s,"path").TrimStart('\\')).Where(p=>p.Length>0).Distinct().ToList();
        static string Literal(string value)=>"'"+value.Replace("'","''")+"'";
        foreach(var batch in paths.Chunk(12)){
            var query="SELECT [System.Id], [System.Title], [System.TeamProject], [System.AreaPath], [System.IterationPath], [System.State], "+
                "[System.AssignedTo], [System.CreatedDate], [System.Tags], [Microsoft.VSTS.Common.Priority] FROM WorkItems "+
                "WHERE [System.TeamProject] = @project AND [System.WorkItemType] = 'Task' AND [System.AreaPath] = "+Literal(cfg.S("area"))+
                " AND [System.IterationPath] IN ("+string.Join(",",batch.Select(Literal))+") ORDER BY [System.Id]";
            foreach(var result in Rows(await Run(["boards","query","--wiql",query,..Scope(cfg)],ct))){
                var item=result;
                if(!item.TryGetProperty("fields",out var f)||!f.TryGetProperty("System.Title",out _))
                    item=await Show(cfg,result.GetProperty("id").GetInt32(),ct);
                items.Add(item);
            }
        }
        return items;
    }
    record Remote(string Title,string? Owner,int Priority,string Status,string Sprint);
    static int ImportTasks(Db db,string team,Row cfg,List<JsonElement> items)
    {
        var count=0;
        foreach(var item in items){
            if(!item.TryGetProperty("id",out var ri) || !ri.TryGetInt32(out var remote) || remote<1 || !item.TryGetProperty("fields",out var f))continue;
            if(!Get(f,"System.TeamProject").Equals(cfg.S("project"),StringComparison.OrdinalIgnoreCase) ||
                !Get(f,"System.AreaPath").Equals(cfg.S("area"),StringComparison.OrdinalIgnoreCase))continue;
            var path=Get(f,"System.IterationPath").TrimStart('\\');
            var sprint=db.One("SELECT id FROM sprints WHERE team=$0 AND path=$1 COLLATE NOCASE",team,path)?.S("id");
            if(sprint==null)continue;
            string? owner=null;
            if(f.TryGetProperty("System.AssignedTo",out var assigned) && assigned.ValueKind!=JsonValueKind.Null){
                var login=assigned.ValueKind==JsonValueKind.Object?Get(assigned,"uniqueName"):assigned.ToString();
                owner=db.One("SELECT uid FROM members WHERE team=$0 AND azure=$1 COLLATE NOCASE",team,login)?.S("uid");
                if(owner==null && login!="")continue;
            }
            var title=Get(f,"System.Title");if(title.Length==0)continue;
            var status=Get(f,"System.State").ToLowerInvariant() switch{
                "done" or "closed" or "completed" or "removed"=>"done","active" or "doing" or "in progress"=>"active","blocked"=>"blocked",_=>"open"};
            var priority=int.TryParse(Get(f,"Microsoft.VSTS.Common.Priority"),out var p)?Math.Clamp(p,1,3):2;
            var snapshot=new Remote(title,owner,priority,status,sprint);
            var linked=db.One("""
                SELECT t.* FROM publications p JOIN tasks t ON p.task=t.id WHERE t.team=$0 AND p.org=$1 COLLATE NOCASE
                AND p.project=$2 COLLATE NOCASE AND p.workId=$3
                """,team,cfg.S("org"),cfg.S("project"),remote);
            if(linked==null){
                var tags=Get(f,"System.Tags").Split(';',StringSplitOptions.TrimEntries);
                if(tags.Any(tag=>tag.StartsWith("octopus-",StringComparison.OrdinalIgnoreCase) && db.One("SELECT 1 FROM publications WHERE tag=$0 COLLATE NOCASE",tag)!=null))continue;
                var id=Store.Id();
                var created=DateTimeOffset.TryParse(Get(f,"System.CreatedDate"),out var date)?date.ToUnixTimeSeconds():Store.Now;
                db.Exec("INSERT INTO tasks(id,team,sprint,title,owner,priority,estimate,status,created,changed) VALUES($0,$1,$2,$3,$4,$5,60,$6,$7,$8)",
                    id,team,sprint,title,owner,priority,status,created,Store.Now);
                db.Exec("INSERT INTO publications(task,tag,state,org,project,azureTeam,area,path,workId) VALUES($0,$1,'linked',$2,$3,$4,$5,$6,$7)",
                    id,"imported-"+Store.Id(),cfg.S("org"),cfg.S("project"),cfg.S("azureTeam"),cfg.S("area"),path,remote);
                db.Exec("INSERT INTO mirrors VALUES($0,$1)",id,JsonSerializer.Serialize(snapshot));
                if(owner!=null)Board.Notify(db,team,owner,id,"Azure te asignó «"+title+"».");
            }else{
                var id=linked.S("id");
                var mirror=db.One("SELECT snapshot FROM mirrors WHERE task=$0",id);
                if(mirror!=null){
                    var old=JsonSerializer.Deserialize<Remote>(mirror.S("snapshot"))!;
                    var local=new Remote(linked.S("title"),linked["owner"] as string,(int)linked.N("priority"),linked.S("status"),linked.S("sprint"));
                    var next=new Remote(local.Title==old.Title?title:local.Title,local.Owner==old.Owner?owner:local.Owner,
                        local.Priority==old.Priority?priority:local.Priority,local.Status==old.Status?status:local.Status,local.Sprint==old.Sprint?sprint:local.Sprint);
                    if(next!=local){
                        if(next.Owner!=local.Owner||next.Status is "done" or "blocked")Board.Stop(db,id);
                        db.Exec("UPDATE tasks SET title=$1,owner=$2,priority=$3,status=$4,sprint=$5,revision=revision+1,changed=$6 WHERE id=$0",
                            id,next.Title,next.Owner,next.Priority,next.Status,next.Sprint,Store.Now);
                        if(next.Owner!=local.Owner && next.Owner!=null)Board.Notify(db,team,next.Owner,id,"Azure te asignó «"+next.Title+"».");
                        if(next.Status!=local.Status)db.Exec("INSERT INTO events VALUES($0,$1,$2,'azure',$3,$4)",Store.Id(),team,id,"status."+next.Status,Store.Now);
                    }
                }
                db.Exec("INSERT INTO mirrors VALUES($0,$1) ON CONFLICT(task) DO UPDATE SET snapshot=excluded.snapshot",id,JsonSerializer.Serialize(snapshot));
            }
            count++;
        }
        return count;
    }
}
