import {workboard} from "./workboard.js";
import {e,btn,opt,select,avatar,states,prio,tabs,trig,acts,pub,duration,secs,when,idAttr,empty,heading,field,choices} from "./ui.js";
export function boardViews(s){
 const d=s.board,g=d.team,people=d.members,all=d.tasks.filter(t=>t.sprint===s.sprint);
 const open=all.filter(t=>t.status!=="done");
 const taskBtn=t=>btn("task",t.title,"link",idAttr(t.id));
 const band=t=>{const hours=(Date.now()/1000-t.created)/3600;return hours>=g.red?0:hours>=g.amber?1:2};
 const names=["Crítica","Atención","Reciente"],ranges=["Desde "+g.red+" h",g.amber+" a <"+g.red+" h","Menos de "+g.amber+" h"];
 const used=t=>t.seconds+(t.started?Math.max(0,Date.now()/1000-d.now):0);
 const remaining=t=>Math.max(0,t.estimate-used(t)/60);
 const sort=(a,b)=>Number(!!b.started)-Number(!!a.started)||(g.ordering==="age"?a.created-b.created||a.priority-b.priority:a.priority-b.priority||a.created-b.created);
 const chip=t=>`<span class="priority p${t.priority}">P${t.priority} · ${prio[t.priority]}</span>`;
 const personOpts=people.map(p=>opt(p.id,p.name,p.id===s.person?p.id:"")).join("");
 const toolbar=()=>`<div class="controls">${select("Sprint","sprintFilter",d.sprints.map(p=>opt(p.id,p.name,s.sprint)).join(""))}</div>`;
 const queue=open.filter(t=>t.owner===s.person&&t.status!=="blocked").sort(sort);
 const metricsWindow=Number(s.period||7);
 const dayStart=Date.UTC(new Date().getUTCFullYear(),new Date().getUTCMonth(),new Date().getUTCDate())/1000;
 const start=dayStart-(metricsWindow-1)*86400,now=Date.now()/1000,ids=new Set(all.map(t=>t.id));
 const board = () => workboard(s, { all, open, remaining, sort, band });
 function agenda(){
    let mins=0;const cap=g.capacity*60;
    function slot(n,end){const day=Math.max(0,Math.floor((n-(end?1:0))/cap));const date=new Date((dayStart+day*86400)*1000);
        const m=9*60+n-day*cap;return date.toLocaleDateString("es",{weekday:"short",day:"numeric",month:"short",timeZone:"UTC"})+" · "+String(Math.floor(m/60)).padStart(2,"0")+":"+String(m%60).padStart(2,"0")}
    const rows=queue.map(t=>{const from=mins;mins+=Math.max(1,Math.ceil(remaining(t)));return `<div class="line"><div class="grow">${taskBtn(t)}<small>${slot(from,false)} → ${slot(mins,true)} UTC</small></div>${chip(t)}<b>${duration(remaining(t))}</b></div>`}).join("");
    const blocked=open.filter(t=>t.owner===s.person&&t.status==="blocked");
    return heading("Agenda sugerida","Plan diario calculado con el tiempo restante y el orden del equipo.")+toolbar()+`<section class="section">${select("Responsable","personFilter",personOpts)}<p class="sub">Jornadas de ${g.capacity} h desde las 09:00 UTC. Primero el foco actual, después ${g.ordering==="age"?"antigüedad":"prioridad"}.</p>${rows||empty("Agenda libre","Las tareas disponibles de esta persona aparecerán aquí.")}</section><section class="section"><h3>Bloqueadas · ${blocked.length}</h3>${blocked.map(t=>'<div class="line">'+taskBtn(t)+'<small>'+e(t.reason)+'</small></div>').join("")}</section>`;
 }
 function focus(){
    const q=open.filter(t=>t.owner===s.user.id&&t.status!=="blocked").sort(sort),t=q[0];
    const clock=t?`<div class="clock mono" data-clock="${t.id}">${secs(used(t))}</div>`:"";
    return heading("Mi foco","Tu tarea actual y el trabajo que sigue.")+toolbar()+`<div class="grid2"><section class="section"><span class="pill focus">${t?.started?"En foco":"Próxima tarea"}</span>${t?`<h2 class="top-spaced">${e(t.title)}</h2>${clock}${btn(t.started?"pause":"play",t.started?"Pausar":"Iniciar foco","primary",idAttr(t.id),"focus")} ${btn("task","Detalles","",idAttr(t.id))}`:empty("Sin trabajo disponible","Podés crear una tarea en tu columna del tablero.")}</section><section class="section"><h2>A continuación</h2>${q.slice(1).map(x=>'<div class="line"><div class="grow">'+taskBtn(x)+'</div>'+chip(x)+'</div>').join("")||empty("La cola está libre")}</section></div>`;
 }
 function metrics(){
    const intervals=d.intervals.filter(f=>ids.has(f.task)),seconds=intervals.reduce((a,f)=>a+Math.max(0,Math.min(f.stop??now,now)-Math.max(start,f.start)),0);
    const finished=new Set(d.events.filter(ev=>ids.has(ev.task)&&ev.kind==="status.done"&&ev.at>=start).map(ev=>ev.task)).size;
    const stats=[[finished,"Completadas en el período"],[duration(seconds/60),"Foco en el período"],[open.filter(t=>t.status==="active"||t.started).length,"En curso ahora"],[open.filter(t=>t.status==="blocked").length,"Bloqueadas ahora"]];
    return heading("Medición del equipo","Actividad del sprint en UTC y carga actual por responsable.")+toolbar()+select("Período UTC","periodFilter",[1,7,30].map(v=>opt(v,v===1?"Hoy":"Últimos "+v+" días",metricsWindow)).join(""))+
    `<div class="stats">${stats.map(([v,n])=>'<div class="stat"><small>'+n+'</small><strong>'+e(v)+'</strong></div>').join("")}</div><div class="grid2"><section class="section"><h2>Antigüedad del trabajo</h2>${names.map((n,i)=>{const num=open.filter(t=>band(t)===i).length;return `<div class="line"><div class="grow">${n}<small>${e(ranges[i])}</small></div><b>${num}</b><progress class="progress" value="${num}" max="${Math.max(1,open.length)}"></progress></div>`}).join("")}</section><section class="section"><h2>Carga asignada</h2>${people.map(p=>'<div class="line">'+avatar(p.name)+'<span class="grow">'+e(p.name)+'</span><b>'+duration(open.filter(t=>t.owner===p.id).reduce((a,t)=>a+remaining(t),0))+'</b></div>').join("")}</section></div>`;
 }
 return {board,agenda,focus,metrics};
}
