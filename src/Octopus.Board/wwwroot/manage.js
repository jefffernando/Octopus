import {icon,e,btn,opt,select,avatar,states,prio,trig,acts,pub,when,idAttr,empty,heading,field,choices} from "./ui.js";
export function settings(s){
 const d=s.board,g=d.team,admin=d.role==="admin";
 const member=p=>`<div class="line">${avatar(p.name)}<div class="grow"><b>${e(p.name)}</b><small>${e(p.login||"Pendiente de vincular")} · ${p.role==="admin"?"Administrador":"Integrante"}${p.azure?" · Azure "+e(p.azure):""}</small></div>${admin?btn("member","Editar","",idAttr(p.id)):""}</div>`;
 return heading("Configuración del equipo",g.name,admin?btn("member","Agregar integrante","primary","","plus"):"")+
 `<div class="grid2"><section class="section"><h2>Integrantes</h2>${d.members.map(member).join("")}</section><section class="section"><h2>Sprints</h2>${d.sprints.map(p=>'<div class="line"><div class="grow"><b>'+e(p.name)+'</b><small>'+e(p.path||"Sprint interno")+'</small></div></div>').join("")}${admin?btn("sprint","Nuevo sprint","link","","plus"):""}</section></div>
 <section class="section"><h2>Planificación y Azure DevOps</h2><p class="sub">Atención desde ${g.amber} h · Crítica desde ${g.red} h · ${g.capacity} h de capacidad diaria.</p>
 <p class="sub">${g.org?e(g.org)+" / "+e(g.project)+" / "+e(g.azureTeam):"La integración con Azure está pendiente de configuración."}</p>
 ${admin?`<div class="actions">${btn("settings-form","Editar configuración")}${btn("sync","Sincronizar integrantes, sprints y tareas","",g.bindingApproved?"":"disabled","sync")}</div>`:""}</section>`;
}
export function rules(s){
 const d=s.board,admin=d.role==="admin";
 return heading("Reglas del equipo","Automatizaciones de foco, prioridad y resúmenes personales.",admin?btn("rule","Nueva regla","primary","","plus"):"")+
 `<section class="section rule-collection"><h2>Reglas configuradas</h2>${d.rules.map(r=>`<article class="rule-entry"><div class="rule-entry-head"><strong>${e(r.name)}</strong><span class="rule-enabled ${r.enabled?"on":""}">${r.enabled?"Activa":"Pausada"}</span>${admin?btn("rule","Editar","",idAttr(r.id)):""}</div>
 <div class="rule-path"><span>${icon(r.trigger==="schedule"?"clock":"sprint")}${e(trig[r.trigger])}</span><i aria-hidden="true">→</i><span>${icon(r.action==="notify"||r.action==="digest"?"bell":"rules")}${e(acts[r.action])}</span></div>
 ${r.trigger==="schedule"?`<small>${r.hour}:00 UTC · ${r.days==="daily"?"Todos los días":"Lunes a viernes"}</small>`:""}</article>`).join("")||empty("Todavía no hay reglas","Definí qué debe ocurrir cuando alguien inicia el foco o cambia una prioridad.")}</section>
 <section class="section"><h2>Historial de ejecución</h2>${d.history.map(r=>`<div class="line"><div class="grow"><b>${e(r.name||"Regla eliminada")}</b><small>${e(r.detail)}</small></div><small>${when(r.at)}</small></div>`).join("")||empty("Sin ejecuciones registradas")}</section>
 ${d.transitions.length?`<section class="section"><h2>Cambios en Azure</h2>${d.transitions.map(x=>`<div class="line"><span class="grow">${e(d.tasks.find(t=>t.id===x.task)?.title)} → ${e(x.state)}<small>${e(x.detail)}</small></span><span class="pill">${e(({working:"En proceso",done:"Aplicado",pending:"Pendiente",uncertain:"Por verificar"})[x.status])}</span></div>`).join("")}</section>`:""}`;
}
export function setupFields(g,canBind){return `<div class="fields">${field("Atención desde (horas)","amber",g.amber,"number",'min="1" max="8760" required')}${field("Crítica desde (horas)","red",g.red,"number",'min="2" max="17520" required')}
 ${field("Horas por jornada","capacity",g.capacity,"number",'min="1" max="15" required')}${select("Orden de la agenda","ordering",opt("priority","Prioridad y antigüedad",g.ordering)+opt("age","Antigüedad y prioridad",g.ordering))}
 <h3 class="wide">Azure DevOps</h3>${canBind?`${field("Organización (URL)","org",g.org,"url",'placeholder="https://dev.azure.com/organizacion"')}${field("Proyecto (nombre)","project",g.project)}${field("Equipo de Azure","azureTeam",g.azureTeam)}${field("Ruta de área","area",g.area)}`:`<div class="wide hint">El administrador de la instancia autoriza este destino. ${g.bindingApproved?e([g.org,g.project,g.azureTeam,g.area].join(" / ")):"Pendiente de autorización."}</div>`}</div>`;}
export function ruleFields(r={}){
 return `<div class="rule-name">${field("Nombre","name",r.name,"text","required maxlength=100")}<label class="check"><input name="enabled" type="checkbox" ${r.enabled===0?"":"checked"}>Regla activa</label></div>
 <div class="flow-editor"><section class="flow-step"><span class="flow-icon">${icon("sprint")}</span><div><h3>Cuando</h3>${select("Disparador","trigger",choices(trig,r.trigger||"play"))}
 <div class="fields"><div class="schedule-control">${field("Hora UTC","hour",r.hour??9,"number",'min="0" max="23" required')}</div><div class="schedule-control">${select("Frecuencia","days",opt("weekdays","Lunes a viernes",r.days)+opt("daily","Todos los días",r.days))}</div></div></div></section>
 <section class="flow-step"><span class="flow-icon">${icon("filter")}</span><div><h3>Si se cumple</h3><div class="fields">${select("Si la prioridad es","priority",opt(0,"Cualquiera",r.priority)+choices(prio,r.priority))}${select("Si el estado es","status",opt("","Cualquiera",r.status)+choices(states,r.status))}</div></div></section>
 <section class="flow-step"><span class="flow-icon">${icon("rules")}</span><div><h3>Entonces</h3>${select("Acción","action",choices(acts,r.action||"notify"))}<div id="rule-value"></div></div></section></div>
 <div id="preview-output" class="hint" hidden></div>`;
}
export function adjustRule(form,initial=""){
 const scheduled=form.trigger.value==="schedule";
 for(const node of form.querySelectorAll(".schedule-control"))node.hidden=!scheduled;
 for(const o of form.action.querySelectorAll("option"))o.disabled=(o.value==="digest")!==scheduled;
 if(scheduled)form.action.value="digest";else if(form.action.value==="digest")form.action.value="notify";
 const val=form.querySelector("#rule-value"),v=form.action.value;
 val.innerHTML=v==="status"?select("Nuevo estado","value",choices(states,initial||"active")):
 v==="azureState"?field("Estado exacto en Azure","value",initial,"text","required"):
 v==="notify"?field("Texto del aviso","value",initial):"";
}
