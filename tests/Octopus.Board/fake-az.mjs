// An isolated, deterministic CLI process. No network or Azure credentials.
import fs from "node:fs";
import path from "node:path";
const args=process.argv.slice(2),dir=process.env.OCTOPUS_FAKE_DIR;
const log=x=>fs.appendFileSync(path.join(dir,"calls.jsonl"),JSON.stringify(x)+"\n");
const value=k=>args[args.indexOf(k)+1];
const fields=(title,tag)=>({"System.Title":title,"System.TeamProject":"Project","System.AreaPath":"Project\\Area",
    "System.IterationPath":"Project\\Sprint","System.AssignedTo":{uniqueName:"ana@example.test"},"System.State":"Active",
    "System.CreatedDate":"2026-01-01T12:00:00Z","System.Tags":tag,"Microsoft.VSTS.Common.Priority":2});
const stored=path.join(dir,"items.json");
let items=fs.existsSync(stored)?JSON.parse(fs.readFileSync(stored,"utf8")):[{id:100,fields:fields("Tarea existente","")}];
const reply=v=>process.stdout.write(JSON.stringify(v));
log(args);
if(args[1]==="invoke" && fs.existsSync(path.join(dir,"hold"))){
    fs.writeFileSync(path.join(dir,"working"),"");
    for(let i=0;i<160 && fs.existsSync(path.join(dir,"hold"));i++)await new Promise(r=>setTimeout(r,100));
}
if(args[1]==="team")reply([{identity:{displayName:"Ana",uniqueName:"ana@example.test"}},{identity:{displayName:"Integrante sin tareas",uniqueName:"idle@example.test"}}]);
else if(args[1]==="iteration")reply([{name:"Sprint Azure",path:"Project\\Sprint"}]);
else if(args[1]==="invoke")reply({field:{referenceName:"System.AreaPath"},values:[{value:"Project\\Area",includeChildren:false}]});
else if(args[1]==="query"){
    const q=value("--wiql");
    if(q.includes("CONTAINS")){
        const tag=q.match(/'(octopus-[a-f0-9]+)'/)[1];
        reply(fs.existsSync(path.join(dir,"hide"))?[]:items.filter(i=>i.fields["System.Tags"]===tag).map(i=>({id:i.id})));
    }else reply(items);
}
else if(args[2]==="show"){
    const item=items.find(i=>i.id===Number(value("--id")));
    if(fs.existsSync(path.join(dir,"wrong-iteration")))item.fields["System.IterationPath"]="Other";
    reply(item);
}
else if(args[2]==="create"){
    const tag=value("--fields").replace("System.Tags=","");
    const item={id:101+items.length,fields:fields(value("--title"),tag)};
    item.fields["System.AssignedTo"]={uniqueName:value("--assigned-to")};
    if(value("--title")==="Responsable incorrecto")item.fields["System.AssignedTo"]={uniqueName:"idle@example.test"};
    items.push(item);fs.writeFileSync(stored,JSON.stringify(items));
    if(item.fields["System.Title"].includes("Ambigua"))process.exit(1);
    reply(item);
}
else if(args[2]==="update"){
    const item=items.find(i=>i.id===Number(value("--id")));item.fields["System.State"]=value("--state");fs.writeFileSync(stored,JSON.stringify(items));reply(item);
}else process.exit(2);
