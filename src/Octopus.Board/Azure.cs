using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Octopus.Board;

public sealed partial class Azure
{
    public static bool ValidOrg(string org)=>Regex.IsMatch(org,@"^https://dev\.azure\.com/[A-Za-z0-9][A-Za-z0-9-]{0,99}$",RegexOptions.IgnoreCase);
    static ProcessStartInfo StartInfo()
    {
        var custom=Environment.GetEnvironmentVariable("OCTOPUS_AZ_EXECUTABLE");
        if(!string.IsNullOrEmpty(custom)){
            if(!Path.IsPathFullyQualified(custom))throw new Problem(400,"La ruta de la CLI debe ser absoluta.");
            var psi=new ProcessStartInfo(custom);
            var script=Environment.GetEnvironmentVariable("OCTOPUS_AZ_ENTRYPOINT");
            if(!string.IsNullOrEmpty(script))psi.ArgumentList.Add(script);
            return psi;
        }
        if(!OperatingSystem.IsWindows())return new ProcessStartInfo("az");
        var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator).Select(d=>d.Trim().Trim('"'))
            .Concat(new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}
                .Select(f=>Path.Combine(Environment.GetFolderPath(f),"Microsoft SDKs","Azure","CLI2","wbin")));
        foreach(var dir in dirs.Where(Path.IsPathFullyQualified)){
            var exe=Path.Combine(dir,"az.exe");if(File.Exists(exe))return new ProcessStartInfo(exe);
            if(!File.Exists(Path.Combine(dir,"az.cmd")) && !File.Exists(Path.Combine(dir,"az.bat")))continue;
            var py=Path.GetFullPath(Path.Combine(dir,"..","python.exe"));if(!File.Exists(py))continue;
            var psi=new ProcessStartInfo(py);foreach(var a in new[]{"-I","-X","utf8","-m","azure.cli"})psi.ArgumentList.Add(a);
            return psi;
        }
        throw new Problem(503,"Azure CLI no está disponible en el servidor.");
    }
    static async Task<JsonElement> Run(string[] args,CancellationToken ct)
    {
        var psi=StartInfo();
        psi.UseShellExecute=false;psi.RedirectStandardError=true;psi.RedirectStandardOutput=true;psi.CreateNoWindow=true;
        psi.Environment["AZURE_EXTENSION_USE_DYNAMIC_INSTALL"]="no";
        foreach(var a in args.Concat(["--only-show-errors","--output","json"]))psi.ArgumentList.Add(a);
        using var proc=new Process{StartInfo=psi};
        try{proc.Start();}catch(Win32Exception){throw new Problem(503,"No se pudo iniciar Azure CLI.");}
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try{
            var output=proc.StandardOutput.ReadToEndAsync(timeout.Token);var error=proc.StandardError.ReadToEndAsync(timeout.Token);
            await proc.WaitForExitAsync(timeout.Token);await error;
            if(proc.ExitCode!=0)throw new Problem(502,"Azure CLI devolvió un error. Revisá la autenticación, los permisos y la configuración.");
            return JsonSerializer.Deserialize<JsonElement>(await output);
        }catch(OperationCanceledException){try{proc.Kill(true);}catch(InvalidOperationException){}throw new Problem(504,"Azure CLI superó el tiempo disponible.");}
        catch(JsonException){throw new Problem(502,"La respuesta de Azure CLI no es válida.");}
    }
    static void RequireBinding(Db db,string team,Row destination)
    {
        var current=db.Need("SELECT * FROM teams WHERE id=$0",team);
        if(current.N("bindingApproved")!=1 || new[]{"org","project","azureTeam","area"}.Any(key=>current.S(key)!=destination.S(key)))
            throw new Problem(409,"El destino de Azure requiere aprobación de la instancia o cambió desde la solicitud.");
    }
    static string[] Scope(Row r)=>["--org",r.S("org"),"--project",r.S("project")];
    static string Get(JsonElement j,string name)=>j.ValueKind==JsonValueKind.Object && j.TryGetProperty(name,out var v)?v.ToString():"";
    static JsonElement[] Rows(JsonElement j)
    {
        if(j.ValueKind==JsonValueKind.Object && j.TryGetProperty("value",out var value))j=value;
        if(j.ValueKind!=JsonValueKind.Array)throw new Problem(502,"Azure no devolvió la lista esperada.");
        return j.EnumerateArray().ToArray();
    }
    static void Config(Row r)
    {
        if(!ValidOrg(r.S("org")) || r.S("project")=="" || r.S("azureTeam")=="")throw new Problem(400,"Configurá la organización, el proyecto y el equipo de Azure.");
    }
    static async Task<List<(string Login,string Name)>> Roster(Row cfg,CancellationToken ct)
    {
        var list=new List<(string,string)>();
        for(int skip=0;;skip+=100){
            var page=Rows(await Run(["devops","team","list-member","--team",cfg.S("azureTeam"),"--top","100","--skip",skip.ToString(),..Scope(cfg)],ct));
            foreach(var item in page){
                var identity=item.GetProperty("identity");var login=Get(identity,"uniqueName");
                if(login!="")list.Add((login,Get(identity,"displayName")));
            }
            if(page.Length<100)return list;
        }
    }
    public async Task<object> Sync(Store s,string team,string uid,CancellationToken ct)
    {
        Row cfg;using(var db=s.Open()){Board.Access(db,team,uid,true);cfg=db.Need("SELECT * FROM teams WHERE id=$0",team);RequireBinding(db,team,cfg);}
        Config(cfg);var roster=await Roster(cfg,ct);
        var sprints=Rows(await Run(["boards","iteration","team","list","--team",cfg.S("azureTeam"),..Scope(cfg)],ct));
        await VerifyArea(cfg,ct);
        var remoteTasks=await ReadTeamTasks(cfg,sprints,ct);
        return s.Write<object>(db=>{
            Board.Access(db,team,uid,true);RequireBinding(db,team,cfg);
            foreach(var (login,name) in roster){
                if(db.One("SELECT 1 FROM members WHERE team=$0 AND azure=$1 COLLATE NOCASE",team,login)!=null)continue;
                var id=Store.Id();db.Exec("INSERT INTO users(id,name) VALUES($0,$1)",id,name==""?login:name);
                db.Exec("INSERT INTO members VALUES($0,$1,'member',$2)",team,id,login);
            }
            foreach(var sp in sprints){
                var path=Get(sp,"path").TrimStart('\\');if(path=="")continue;
                if(db.One("SELECT 1 FROM sprints WHERE team=$0 AND path=$1 COLLATE NOCASE",team,path)==null)
                    db.Exec("INSERT INTO sprints VALUES($0,$1,$2,$3)",Store.Id(),team,Get(sp,"name"),path);
            }
            var count=ImportTasks(db,team,cfg,remoteTasks);
            return new {members=roster.Count,sprints=sprints.Length,tasks=count};
        });
    }
    public static void Queue(Db db,string team,string task)
    {
        if(db.One("SELECT 1 FROM publications WHERE task=$0",task)!=null)throw new Problem(409,"Ya existe una solicitud de publicación.");
        db.Exec("""
            INSERT INTO publications(task,tag,state,org,project,azureTeam,area,path,requestedTitle,requestedAssignee)
            SELECT t.id,$2,'pending',g.org,g.project,g.azureTeam,g.area,s.path,t.title,COALESCE(m.azure,'') FROM tasks t JOIN teams g ON t.team=g.id
                JOIN sprints s ON s.id=t.sprint LEFT JOIN members m ON m.team=t.team AND m.uid=t.owner WHERE t.id=$0 AND t.team=$1
            """,task,team,"octopus-"+Store.Id());
    }
    public static object Retry(Db db,string team,string task)
    {
        var p=db.Need("SELECT p.* FROM publications p JOIN tasks t ON t.id=p.task WHERE t.team=$0 AND p.task=$1",team,task);
        switch(p.S("state")){
            case "uncertain":RequireBinding(db,team,p);db.Exec("UPDATE publications SET state='reconcile',detail='' WHERE task=$0",task);break;
            case "failed" when p.N("issued")==0:
                db.Exec("""
                    UPDATE publications SET (org,project,azureTeam,area,path,requestedTitle,requestedAssignee)=
                    (SELECT g.org,g.project,g.azureTeam,g.area,s.path,t.title,COALESCE(m.azure,'') FROM tasks t JOIN teams g ON g.id=t.team
                    JOIN sprints s ON s.id=t.sprint LEFT JOIN members m ON m.team=t.team AND m.uid=t.owner WHERE t.id=$0),
                    state='pending',detail='' WHERE task=$0
                    """,task);break;
            default:throw new Problem(409,"La publicación no admite esta acción.");
        }
        return new {ok=true};
    }
    static async Task VerifyArea(Row p,CancellationToken ct)
    {
        Config(p);
        if(p.S("area")=="")throw new Problem(400,"Configurá la ruta de área del equipo de Azure.");
        var remote=await Run(["devops","invoke","--area","work","--resource","teamfieldvalues","--route-parameters",
            "project="+p.S("project"),"team="+p.S("azureTeam"),"--org",p.S("org")],ct);
        if(!remote.TryGetProperty("field",out var field) || Get(field,"referenceName")!="System.AreaPath" || !remote.TryGetProperty("values",out var areas))
            throw new Problem(409,"No se pudo comprobar el área del equipo de Azure.");
        if(!Rows(areas).Any(v=>p.S("area").Equals(Get(v,"value"),StringComparison.OrdinalIgnoreCase) ||
            (v.TryGetProperty("includeChildren",out var children) && children.ValueKind==JsonValueKind.True && p.S("area").StartsWith(Get(v,"value")+"\\",StringComparison.OrdinalIgnoreCase))))
            throw new Problem(409,"El área configurada no pertenece al equipo de Azure.");
    }
    static bool Verified(Row p,JsonElement item)
    {
        if(!item.TryGetProperty("fields",out var fields))return false;
        return Get(fields,"System.TeamProject").Equals(p.S("project"),StringComparison.OrdinalIgnoreCase)
            && Get(fields,"System.AreaPath").Equals(p.S("area"),StringComparison.OrdinalIgnoreCase)
            && (p.S("tag").StartsWith("imported-",StringComparison.Ordinal) ? Get(item,"id")==p.S("workId") : Get(fields,"System.Tags").Split(';',StringSplitOptions.TrimEntries).Contains(p.S("tag"),StringComparer.OrdinalIgnoreCase));
    }
    static bool VerifiedOrder(Row p,JsonElement item)
    {
        if(!Verified(p,item) || p.S("requestedAssignee")=="" || p.S("path")=="")return false;
        var fields=item.GetProperty("fields");
        return fields.TryGetProperty("System.AssignedTo",out var assigned) &&
            Get(assigned,"uniqueName").Equals(p.S("requestedAssignee"),StringComparison.OrdinalIgnoreCase) &&
            Get(fields,"System.IterationPath").TrimStart('\\').Equals(p.S("path"),StringComparison.OrdinalIgnoreCase);
    }
    public async Task<bool> Process(Store s,CancellationToken ct)
    {
        var p=s.Write(db=>{
            db.Exec("""
                UPDATE publications SET state=CASE WHEN issued=1 THEN 'uncertain' ELSE 'failed' END,detail='La operación se interrumpió. Revisá su estado.',lease=NULL
                WHERE state='working' AND expires<$0
                """,Store.Now);
            var row=db.One("""
                SELECT p.*,t.team AS localTeam FROM publications p JOIN tasks t ON t.id=p.task WHERE p.state IN ('pending','reconcile') ORDER BY p.rowid LIMIT 1
                """);
            if(row==null)return null;
            row["lease"]=Store.Id();db.Exec("UPDATE publications SET state='working',lease=$1,expires=$2 WHERE task=$0",row.S("task"),row.S("lease"),Store.Now+180);
            return row;
        });
        if(p==null)return false;
        var task=p.S("task");var lease=p.S("lease");var issued=p.N("issued")!=0;
        try{
            using(var db=s.Open())RequireBinding(db,p.S("localTeam"),p);
            await VerifyArea(p,ct);
            JsonElement item;
            if(issued){
                var tag=p.S("tag");
                var candidates=Rows(await Run(["boards","query","--wiql","SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Tags] CONTAINS '"+tag+"'",..Scope(p)],ct));
                if(candidates.Length!=1)throw new Problem(409,"No hay una coincidencia única con la marca de Octopus. Consultá de nuevo después de revisar Azure.");
                item=await Show(p,candidates[0].GetProperty("id").GetInt32(),ct);
            }else{
                if(p.S("requestedTitle")=="" || p.S("requestedAssignee")=="" || !(await Roster(p,ct)).Any(m=>m.Login.Equals(p.S("requestedAssignee"),StringComparison.OrdinalIgnoreCase)))
                    throw new Problem(400,"Vinculá al responsable con un integrante del equipo de Azure.");
                if(p.S("path")=="")throw new Problem(400,"El sprint necesita una ruta de iteración de Azure.");
                var iterations=Rows(await Run(["boards","iteration","team","list","--team",p.S("azureTeam"),..Scope(p)],ct));
                if(!iterations.Any(it=>Get(it,"path").TrimStart('\\').Equals(p.S("path"),StringComparison.OrdinalIgnoreCase)))
                    throw new Problem(409,"La iteración no está asignada al equipo de Azure.");
                // Persist ambiguity before starting the only non-idempotent remote operation.
                if(s.Write(db=>{RequireBinding(db,p.S("localTeam"),p);
                    return db.Exec("UPDATE publications SET issued=1,expires=$2 WHERE task=$0 AND lease=$1 AND state='working'",task,lease,Store.Now+180);
                })!=1)return true;
                issued=true;
                item=await Run(["boards","work-item","create","--type","Task","--title",p.S("requestedTitle"),"--assigned-to",p.S("requestedAssignee"),
                    "--area",p.S("area"),"--iteration",p.S("path"),"--fields","System.Tags="+p.S("tag"),..Scope(p)],ct);
            }
            if(!VerifiedOrder(p,item) || !item.TryGetProperty("id",out var id) || !id.TryGetInt32(out var number) || number<=0)
                throw new Problem(409,"La respuesta no coincide con el proyecto, el área, la marca, el responsable o la iteración solicitados.");
            s.Write(db=>db.Exec("UPDATE publications SET state='linked',workId=$2,detail='',lease=NULL WHERE task=$0 AND lease=$1",task,lease,number));
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            s.Write(db=>db.Exec("UPDATE publications SET state=$2,detail=$3,lease=NULL WHERE task=$0 AND lease=$1",
                task,lease,issued?"uncertain":"failed",ex is Problem?ex.Message:"No se pudo verificar la respuesta de Azure."));
        }
        return true;
    }
    static Task<JsonElement> Show(Row p,int id,CancellationToken ct)=>Run(["boards","work-item","show","--id",id.ToString(),"--org",p.S("org")],ct);
    public async Task<bool> Transition(Store s,CancellationToken ct)
    {
        var job=s.Write(db=>{
            var row=db.One("SELECT p.*,t.team AS localTeam,x.id AS job,x.state AS target FROM transitions x JOIN publications p ON p.task=x.task JOIN tasks t ON t.id=x.task WHERE x.status='pending' AND p.state='linked' ORDER BY x.rowid LIMIT 1");
            if(row!=null)db.Exec("UPDATE transitions SET status='working',detail=$1 WHERE id=$0",row.S("job"),Store.Now.ToString());
            db.Exec("UPDATE transitions SET status='uncertain',detail='Verificá el estado en Azure.' WHERE status='working' AND CAST(detail AS INTEGER)<$0",Store.Now-180);
            return row;
        });
        if(job==null)return false;
        try{
            using(var db=s.Open())RequireBinding(db,job.S("localTeam"),job);
            await VerifyArea(job,ct);
            if(!Verified(job,await Show(job,(int)job.N("workId"),ct)))throw new Problem(409,"El vínculo de Azure cambió.");
            using(var db=s.Open())RequireBinding(db,job.S("localTeam"),job);
            await Run(["boards","work-item","update","--id",job.S("workId"),"--state",job.S("target"),"--org",job.S("org")],ct);
            s.Write(db=>db.Exec("UPDATE transitions SET status='done',detail='' WHERE id=$0",job.S("job")));
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            s.Write(db=>db.Exec("UPDATE transitions SET status='uncertain',detail=$1 WHERE id=$0",job.S("job"),ex is Problem?ex.Message:"Verificá el estado en Azure."));
        }
        return true;
    }
}
