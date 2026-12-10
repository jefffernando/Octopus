// Run after dotnet publish. Only Node built-ins, a temporary SQLite directory and a loopback host are used.
import assert from "node:assert/strict";
import {spawn} from "node:child_process";
import {once} from "node:events";
import fs from "node:fs/promises";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import {fileURLToPath} from "node:url";
const here=path.dirname(fileURLToPath(import.meta.url)),dll=path.resolve(process.argv[2]||"artifacts/board/Octopus.Board.dll");
await fs.access(dll);
const tmp=await fs.mkdtemp(path.join(os.tmpdir(),"octopus-board-test-"));
const portProbe=net.createServer();portProbe.listen(0,"127.0.0.1");await once(portProbe,"listening");
const port=portProbe.address().port;await new Promise(ok=>portProbe.close(ok));
const url="http://127.0.0.1:"+port;
const cfg={...process.env,OCTOPUS_DATA:tmp,OCTOPUS_ADMIN_LOGIN:"admin",OCTOPUS_ADMIN_PASSWORD:"a-secure-test-password",
    OCTOPUS_AZ_EXECUTABLE:process.execPath,OCTOPUS_AZ_ENTRYPOINT:path.join(here,"fake-az.mjs"),OCTOPUS_FAKE_DIR:tmp,
    Logging__LogLevel__Default:"Warning",ASPNETCORE_URLS:url};
let child,logs="",passed=0;
const ok=n=>{passed++;console.log("PASS "+n)};
const delay=n=>new Promise(r=>setTimeout(r,n));
async function start(){
    child=spawn("dotnet",[dll],{cwd:path.dirname(dll),env:cfg,stdio:["ignore","pipe","pipe"]});
    child.stdout.on("data",b=>logs+=b);child.stderr.on("data",b=>logs+=b);
    for(let i=0;i<100;i++){
        if(child.exitCode!==null)throw Error("Host terminated: "+logs);
        try{if((await fetch(url+"/api/me")).status===401)return}catch{}
        await delay(150);
    }
    throw Error("Host failed to start: "+logs);
}
async function stop(){if(!child || child.exitCode!==null || child.signalCode!==null)return;const done=once(child,"exit");child.kill();await done}
function client(){
    let cookie="";
    return async (route,body,expected=200,headers=true)=>{
        const options={method:body===undefined?"GET":"POST",headers:{Cookie:cookie}};
        if(body!==undefined){options.body=JSON.stringify(body);options.headers["Content-Type"]="application/json";if(headers)options.headers["X-Octopus"]="board"}
        const r=await fetch(url+"/api"+route,options),txt=await r.text();
        assert.equal(r.status,expected,route+" returned "+r.status+" "+txt);
        if(r.headers.get("set-cookie"))cookie=r.headers.get("set-cookie").split(";")[0];
        return txt?JSON.parse(txt):null;
    };
}
const admin=client(),ana=client(),other=client();
const cmd=(client,team,action,b,code=200)=>client("/teams/"+team+"/"+action,b,code);
const op=()=>crypto.randomUUID();
const state=(team)=>admin("/teams/"+team);
async function waitFor(fn,label,seconds=30){
    for(let i=0;i<seconds*5;i++){const v=await fn();if(v)return v;await delay(200)}
    throw Error("Timed out: "+label+"\n"+logs.slice(-2000));
}
try{
    await start();
    await admin("/me",undefined,401);await admin("/login",{login:"admin",password:cfg.OCTOPUS_ADMIN_PASSWORD},403,false);
    await admin("/login",{login:"admin",password:cfg.OCTOPUS_ADMIN_PASSWORD});
    const team=(await admin("/teams",{name:"Producto",sprint:"Sprint 1"})).id;
    const second=(await admin("/teams",{name:"Restringido",sprint:"Sprint aparte"})).id;
    const invite=await cmd(admin,team,"member",{name:"Ana",login:"ana",azure:"ana@example.test"});
    await ana("/activate",{login:"ana",code:invite.code,password:"ana-test-password"});
    await other("/activate",{login:"ana",code:invite.code,password:"other-password"},400);
    await ana("/teams/"+second,undefined,403);await cmd(ana,team,"member",{name:"Otro",login:"otro"},403);
    ok("session, CSRF, single-use invitation, role and team boundaries");
    const board=await state(team),sprint=board.sprints[0].id,owner=invite.id;
    const payload={op:op(),title:"Trabajo interno",owner,sprint,priority:2,estimate:45,destination:"local"};
    const [first,replay]=await Promise.all([cmd(admin,team,"create",payload),cmd(admin,team,"create",payload)]);
    assert.deepEqual(first,replay);
    await cmd(admin,team,"create",{...payload,title:"Other"},409);
    let notes=await ana("/inbox");assert.equal(notes.length,1);assert.match(notes[0].message,/Trabajo interno/);assert.equal((await admin("/inbox")).length,0);
    const fresh=await state(team);assert.equal(fresh.tasks.length,1);assert.equal(fresh.tasks[0].publication,null);
    await assert.rejects(fs.access(path.join(tmp,"calls.jsonl")));
    ok("atomic local assignment, durable personal inbox, idempotent concurrent replay and zero Azure CLI calls");
    const rule={name:"Mover al iniciar",trigger:"play",action:"status",value:"active",priority:2};
    await cmd(admin,team,"preview",rule);
    assert.equal((await state(team)).rules.length,0);
    await cmd(admin,team,"rule",rule);
    await cmd(ana,team,"play",{id:first.id,revision:1,op:op()});
    await cmd(admin,team,"edit",{id:first.id,revision:1,op:op(),priority:1},409);
    const next=await cmd(ana,team,"create",{...payload,op:op(),title:"Segundo trabajo"});
    await cmd(ana,team,"play",{id:next.id,revision:1,op:op()});
    const focus=await state(team);
    assert.equal(focus.tasks.filter(t=>t.started!=null).length,1);assert.equal(focus.tasks.find(t=>t.id===first.id).status,"active");
    assert.equal(focus.history.length,2);ok("optimistic editing, single active focus and side-effect-free rule preview");
    await cmd(admin,team,"settings",{org:"https://dev.azure.com/octopus-test",project:"Project",azureTeam:"Team",area:"Project\\Area"});
    const approved=(await state(team)).team;
    const inviteB=await cmd(admin,second,"member",{name:"Bruno",login:"bruno",role:"admin"});
    await other("/activate",{login:"bruno",code:inviteB.code,password:"bruno-test-password"});
    await cmd(admin,team,"member",{name:"Ana",login:"ana",role:"admin",azure:"ana@example.test"});
    for(const [key,value] of Object.entries({org:"https://dev.azure.com/forbidden",project:"Other",azureTeam:"Other",area:"Other"}))
        await cmd(ana,team,"settings",{[key]:value},403);
    await cmd(other,second,"settings",{org:approved.org,project:approved.project,area:approved.area,azureTeam:approved.azureTeam},403);
    await cmd(other,second,"sync",{},409);await cmd(other,team,"sync",{},403);
    await cmd(ana,team,"settings",{amber:12,red:48,capacity:8});
    assert.equal((await state(team)).team.org,approved.org);
    assert.equal((await state(team)).team.capacity,8);
    ok("two team administrators cannot redirect the shared Azure credential; approved scope and planning rights persist");
    const sync=await cmd(ana,team,"sync",{});assert.equal(sync.tasks,1);assert.equal(sync.members,2);
    await cmd(admin,team,"sync",{});
    const merged=await state(team);
    assert.equal(merged.tasks.filter(t=>t.workId===100).length,1);assert(merged.members.some(p=>p.azure==="idle@example.test"));
    assert.equal(merged.tasks.find(t=>t.workId===100).owner,owner);
    assert.equal(merged.tasks.find(t=>t.id===first.id).publication,null);
    ok("Azure roster, idle lanes, iteration and existing Task import with repeat-safe identity");
    const remoteSprint=merged.sprints.find(s=>s.path).id;
    const azureTask=await cmd(admin,team,"create",{...payload,op:op(),sprint:remoteSprint,title:"Ambigua",destination:"azure"});
    const publication=async()=> (await state(team)).tasks.find(t=>t.id===azureTask.id);
    await waitFor(async()=>(await publication()).publication==="uncertain","ambiguous create");
    await fs.writeFile(path.join(tmp,"hide"),"");
    await cmd(admin,team,"retry",{id:azureTask.id});
    await waitFor(async()=>(await publication()).publication==="uncertain","no-match reconciliation");
    await fs.unlink(path.join(tmp,"hide"));
    await cmd(admin,team,"settings",{project:"NewProject"});
    await cmd(ana,team,"retry",{id:azureTask.id},409);
    await cmd(admin,team,"settings",{project:approved.project});
    await fs.writeFile(path.join(tmp,"wrong-iteration"),"");
    await cmd(ana,team,"retry",{id:azureTask.id});
    await waitFor(async()=>(await publication()).publication==="uncertain","wrong iteration is never linked");
    await fs.unlink(path.join(tmp,"wrong-iteration"));
    await stop();await start();
    assert.equal((await ana("/me")).user.id,owner);
    await cmd(admin,team,"retry",{id:azureTask.id});
    await waitFor(async()=>(await publication()).publication==="linked","linked recovery");
    const calls=(await fs.readFile(path.join(tmp,"calls.jsonl"),"utf8")).trim().split("\n").map(x=>JSON.parse(x));
    assert.equal(calls.filter(c=>c.includes("create")).length,1);
    ok("ambiguous create persists across restart, no-match never recreates, exact remote linkage recovers");
    await cmd(admin,team,"rule",{name:"Entrega",trigger:"priority",action:"azureState",value:"In Progress",priority:1});
    const linked=await publication();await cmd(admin,team,"edit",{op:op(),id:linked.id,revision:linked.revision,priority:1});
    await waitFor(async()=>(await state(team)).transitions.some(t=>t.status==="done"),"linked transition");
    await cmd(admin,team,"settings",{project:"NewProject"});
    const idleLink=(await state(team)).tasks.find(t=>t.workId===100);
    await cmd(ana,team,"edit",{op:op(),id:idleLink.id,revision:idleLink.revision,priority:1});
    const suspended=await state(team);
    assert(!suspended.transitions.some(x=>x.task===idleLink.id));assert(suspended.history.some(x=>x.detail.includes("sin vínculo de Azure autorizado")));
    await cmd(admin,team,"settings",{project:approved.project});
    await fs.writeFile(path.join(tmp,"hold"),"");
    const wrong=await cmd(admin,team,"create",{...payload,op:op(),sprint:remoteSprint,title:"Responsable incorrecto",destination:"azure"});
    await waitFor(async()=>{try{await fs.access(path.join(tmp,"working"));return true}catch{return false}},"first publication is in flight");
    await cmd(admin,team,"settings",{area:"NewArea"},409);
    const frozen=await cmd(admin,team,"create",{...payload,op:op(),sprint:remoteSprint,title:"Orden original",destination:"azure"});
    await cmd(admin,team,"edit",{id:frozen.id,op:op(),revision:frozen.revision,title:"Título local nuevo",owner:"",sprint});
    await fs.unlink(path.join(tmp,"hold"));
    await waitFor(async()=>(await state(team)).tasks.find(t=>t.id===wrong.id)?.publication==="uncertain","wrong assignee on create");
    await waitFor(async()=>(await state(team)).tasks.find(t=>t.id===frozen.id)?.publication==="linked","pending original snapshot");
    const remoteItems=JSON.parse(await fs.readFile(path.join(tmp,"items.json"),"utf8"));
    const original=remoteItems.find(i=>i.fields["System.Title"]==="Orden original");
    assert.equal(original.fields["System.AssignedTo"].uniqueName,"ana@example.test");
    assert.equal(original.fields["System.IterationPath"],merged.sprints.find(s=>s.path).path);
    const live=(await state(team)).tasks.find(t=>t.id===frozen.id);
    assert.equal(live.title,"Título local nuevo");assert.equal(live.owner,null);assert.equal(live.sprint,sprint);
    await cmd(ana,team,"retry",{id:wrong.id});
    await waitFor(async()=>(await state(team)).tasks.find(t=>t.id===wrong.id)?.publication==="uncertain","wrong owner on reconciliation");
    const fixable=await cmd(ana,team,"create",{op:op(),title:"Sin cuenta remota",sprint,owner:"",destination:"azure"});
    await waitFor(async()=>(await state(team)).tasks.find(t=>t.id===fixable.id)?.publication==="failed","pre-issue preparation failure");
    await cmd(ana,team,"edit",{op:op(),id:fixable.id,revision:fixable.revision,title:"Orden corregida",sprint:remoteSprint,owner});
    await cmd(ana,team,"retry",{id:fixable.id});
    await waitFor(async()=>(await state(team)).tasks.find(t=>t.id===fixable.id)?.publication==="linked","fresh explicit pre-issue order");
    assert(JSON.parse(await fs.readFile(path.join(tmp,"items.json"),"utf8")).some(i=>i.fields["System.Title"]==="Orden corregida"));
    ok("immutable complete publication order, active binding protection and exact remote assignee/iteration confirmation");
    const preview=await cmd(admin,team,"preview",{name:"Resumen previo",trigger:"schedule",action:"digest",days:"daily",hour:0});
    const visible=await state(team);assert.equal(preview.count,visible.tasks.filter(t=>t.owner).length);assert(!preview.examples.includes("Título local nuevo"));
    await cmd(admin,team,"rule",{name:"Resumen diario",trigger:"schedule",action:"digest",days:"daily",hour:0});
    await waitFor(async()=>(await ana("/inbox")).some(n=>n.message.startsWith("Resumen diario")),"daily run",35);
    await stop();await start();
    assert.equal((await state(team)).history.filter(r=>r.name==="Resumen diario").length,1);
    ok("linked-only transitions and restart-safe personal scheduled digest");
    await ana("/push/subscribe",{endpoint:"https://localhost/private"},400);
    const endpoint="https://fcm.googleapis.com/fcm/send/octopus-test-opaque";
    await ana("/push/subscribe",{endpoint});
    assert.equal((await ana("/push/status",{endpoint})).active,true);
    assert.deepEqual(await admin("/push/notices",{endpoint}),[]);
    await ana("/logout",{},204);await ana("/me",undefined,401);
    await ana("/login",{login:"ana",password:"ana-test-password"});assert.equal((await ana("/push/status",{endpoint})).active,false);
    await cmd(admin,team,"remove-member",{id:owner});await ana("/teams/"+team,undefined,403);
    assert.equal((await ana("/inbox")).length,0);
    ok("recipient-bound subscription, sign-out revocation and immediate removal of team access");
    for(const resource of ["/","/app.js","/manifest.webmanifest","/sw.js","/icon-192.png","/icon-512.png"])
        assert.equal((await fetch(url+resource)).status,200,resource);
    ok("published PWA shell and install assets");
    console.log(passed+" acceptance groups passed.");
}finally{await stop();await fs.rm(tmp,{recursive:true,force:true})}
