import {e,icon,btn,opt,select,avatar,tabs,states,prio,pub,choices,secs,duration,when,idAttr,empty,heading,field,formData,api} from "./ui.js";
import {boardViews} from "./views.js";
import {settings,rules,setupFields,ruleFields,adjustRule} from "./manage.js";
const app=document.querySelector("#app"),dlg=document.querySelector("#dialog"),toast=document.querySelector("#toast");
const params=new URLSearchParams(location.search);
const s={user:null,teams:[],team:params.get("team")||"",board:null,sprint:"",lane:"",person:"",period:7,tab:"board",boardFilter:"all",boardLayout:"",inbox:[],push:false};
let activation=false,busy=false,serial=0,lastSignature="",refreshError="",noticeTimer;
const ctl=(t,b={})=>api("/teams/"+s.team+"/"+t,b);
const people=(value,none=false)=>(none?opt("","Sin asignar",value):"")+s.board.members.map(p=>opt(p.id,p.name,value)).join("");
function say(msg){toast.textContent=msg;clearTimeout(noticeTimer);noticeTimer=setTimeout(()=>toast.textContent="",6500)}
function error(err){
 if(err.status===401&&s.user){s.user=null;s.board=null;dlg.close();render();return}
 const el=dlg.open?dlg.querySelector(".form-error"):app.querySelector(".form-error");
 if(el){el.textContent=err.message;el.hidden=false}else say(err.message);
}
function dialog(title,body){dlg.innerHTML=`<div class="dialog-head"><h2 id="dialog-title">${e(title)}</h2>${btn("close","","icon",'aria-label="Cerrar" title="Cerrar"',"close")}</div><div class="dialog-body"><div class="error form-error" role="alert" hidden></div>${body}</div>`;if(!dlg.open)dlg.showModal()}
function form(id,body,save="Guardar",extra=""){return `<form data-form="${id}">${body}<div class="actions">${extra}<button class="primary" type="submit">${e(save)}</button></div></form>`;}
async function registration(){if(!("serviceWorker" in navigator))return null;await navigator.serviceWorker.register("/sw.js");return navigator.serviceWorker.ready}
async function cleanupBrowser(){
 try{const reg=await navigator.serviceWorker?.getRegistration();if(reg){for(const n of await reg.getNotifications())n.close();await (await reg.pushManager?.getSubscription())?.unsubscribe()}}catch{}
 s.push=false;
}
async function refresh(force=false){
 const seq=++serial;const me=await api("/me");
 const team=me.teams.some(t=>t.id===s.team)?s.team:me.teams[0]?.id||"";
 const [data,notes]=await Promise.all([team?api("/teams/"+team):Promise.resolve(null),api("/inbox")]);
 if(seq!==serial)return;
 const was=s.team;s.team=team;s.user=me.user;s.teams=me.teams;s.board=data;s.inbox=notes;
 if(data){
    if(was!==team||!data.sprints.some(x=>x.id===s.sprint))s.sprint=data.sprints[0]?.id||"";
    if(!data.members.some(x=>x.id===s.person))s.person=me.user.id;
    if(!data.members.some(x=>x.id===s.lane))s.lane="";
 }
 const signature=JSON.stringify([me,data?{...data,now:0,tasks:data.tasks.map(t=>({...t,seconds:t.started?0:t.seconds}))}:null,notes,s.tab]);
 if(force||signature!==lastSignature||refreshError){refreshError="";lastSignature=signature;render()}
}
function auth(){
 const title=activation?"Activar cuenta":"Iniciar sesión";
 return `<main class="auth"><section class="auth-art"><div class="brand"><img alt="" src="/octopus.svg">Octopus</div>
 <div class="auth-matrix" aria-hidden="true">${Array.from({length:24},(_,i)=>`<i class="cell-${i%7}"></i>`).join("")}</div>
 <div class="auth-caption"><h1>Tablero de equipo</h1></div></section>
 <section class="auth-main"><div class="signin"><h2>${title}</h2>${activation?'<p class="sub">Usá el código que te entregó el administrador del equipo.</p>':""}<div class="error form-error" role="alert" hidden></div>
 <form data-form="${activation?"activate":"login"}">${field("Usuario","login","","text",'required autocomplete="username" maxlength="140"')}${activation?field("Código de invitación","code","","text","required"):""}
 ${field(activation?"Nueva contraseña":"Contraseña","password","","password",'required autocomplete="'+(activation?"new-password":"current-password")+'" '+(activation?'minlength="12"':""))}<button class="primary">${title}</button></form>${btn("toggle-auth",activation?"Volver al ingreso":"Tengo una invitación","link")}</div></section></main>`;
}
function inbox(){
 const state=!isSecureContext?"El navegador requiere HTTPS o localhost.":!("PushManager"in window)?"Este navegador no ofrece Web Push.":Notification.permission==="denied"?"El permiso está bloqueado en la configuración del navegador.":s.push?"Los avisos están activos en este navegador.":"Activá los avisos para este navegador.";
 return heading("Bandeja personal","Asignaciones y avisos de tus equipos.")+`<section class="section"><h2>Avisos de escritorio</h2><p class="sub">${e(state)}</p><div class="actions">${btn(s.push?"push-off":"push-on",s.push?"Desactivar avisos":"Activar avisos","",(!isSecureContext||!("PushManager"in window)||Notification.permission==="denied")?"disabled":"")}</div></section>
 <section class="section"><h2>Mis avisos</h2>${s.inbox.map(n=>`<div class="line"><div class="grow">${n.seen?"":'<span class="pill fresh">Nuevo</span> '}<strong>${e(n.message)}</strong><small>${e(n.teamName)} · ${when(n.at)}</small></div>${n.task?btn("open-note","Ver tarea","",idAttr(n.id)):""}${n.seen?"":btn("read","Marcar leído","",idAttr(n.id))}</div>`).join("")||empty("Tu bandeja está al día","Aquí recibirás tus asignaciones y los avisos de las reglas.")}</section>`;
}
function render(){
 if(!s.user){app.innerHTML=auth();return}
 const nav=Object.entries(tabs).map(([k,v])=>btn("tab",v,s.tab===k?"selected":"",'data-tab="'+k+'" '+(s.tab===k?'aria-current="page"':""),k)).join("");
 const badge=s.inbox.filter(n=>!n.seen).length;
 const main=s.tab==="inbox"?inbox():!s.board?heading("Equipos","Tu espacio de trabajo compartido.")+`<section class="section">${empty("Todavía no hay equipos",s.user.siteAdmin?"Creá el primer equipo para organizar su trabajo.":"Pedile al administrador que te agregue al equipo.")}${s.user.siteAdmin?btn("new-team","Crear equipo","primary","","plus"):""}</section>`:
 s.tab==="settings"?settings(s):s.tab==="rules"?rules(s):boardViews(s)[s.tab]();
 const teamPicker = s.teams.length ? `<label class="team-picker">${icon("building")}<select name="teamFilter" aria-label="Equipo activo">${s.teams.map(t=>opt(t.id,t.name,s.team)).join("")}</select>${icon("down")}</label>` : "";
 app.innerHTML=`<div class="shell"><header class="masthead"><div class="mast-inner">
 <div class="brand"><img src="/octopus.svg" alt="">Octopus</div>${teamPicker}
 <nav class="nav" aria-label="Secciones">${nav}</nav>
 <div class="account-tools"><button type="button" class="inbox-button ${s.tab==="inbox"?"selected":""}" data-act="inbox" aria-label="Bandeja${badge?", "+badge+" sin leer":""}" title="Bandeja personal">${icon("bell")}${badge?`<span>${badge}</span>`:""}</button>
 <details class="account-menu"><summary aria-label="Cuenta de ${e(s.user.name)}">${avatar(s.user.name)}${icon("down")}</summary><div class="account-sheet"><strong>${e(s.user.name)}</strong>
 ${s.user.siteAdmin?btn("new-team","Nuevo equipo","","","plus"):""}${btn("logout","Cerrar sesión","","","exit")}</div></details></div></div></header>
 <main class="content view-${s.tab}">${refreshError?'<p class="error">'+e(refreshError)+'</p>':""}${main}</main></div>`;
}
function taskDialog(t,owner){
 const d=s.board,editing=!!t;
 const fields=`<div class="fields"><div class="wide">${field("Título","title",t?.title,"text","required maxlength=250")}</div>${select("Responsable","owner",people(t?.owner??owner??"",true))}
 ${select("Sprint","sprint",d.sprints.map(x=>opt(x.id,x.name,t?.sprint||s.sprint)).join(""))}${select("Prioridad","priority",choices(prio,t?.priority??2))}${field("Estimación total (minutos)","estimate",t?.estimate??60,"number",'min="1" max="40000" required')}
 ${editing?select("Estado","status",choices(states,t.status))+field("Motivo del bloqueo","reason",t.reason):""}
 ${!t?.publication?'<label class="check wide"><input type="checkbox" name="azure">Publicar también en Azure DevOps</label><small class="wide">La asignación se guarda en Octopus y llega a la bandeja del responsable.</small>':""}</div>`;
 const remote=t?.workId&&t.remoteOrg?`<a class="linkout" href="${e(t.remoteOrg)}/${encodeURIComponent(t.remoteProject)}/_workitems/edit/${Number(t.workId)}" target="_blank" rel="noopener noreferrer">Abrir #${Number(t.workId)} en Azure</a>`:"";
 const context=t?`<div class="pills"><span class="pill">${e(states[t.status])}</span><span class="pill">Foco: ${duration(t.seconds/60)}</span>${t.publication?'<span class="pill">Azure · '+e(pub[t.publication])+'</span>':''}</div>
 <p class="muted mini">Apertura · ${when(t.created)}</p>${remote}${t.publicationDetail?'<div class="alert">'+e(t.publicationDetail)+'</div>':""}
 ${s.board.role==="admin"&&["failed","uncertain"].includes(t.publication)?btn("retry",t.publication==="uncertain"?"Comprobar vínculo":"Reintentar publicación","",idAttr(t.id)):""}
 ${t.owner===s.user.id&&!["done","blocked"].includes(t.status)?btn(t.started?"pause":"play",t.started?"Pausar foco":"Iniciar foco","",idAttr(t.id),"focus"):""}`:"";
 dialog(editing?"Detalle de tarea":"Crear tarea",context+form(editing?"edit":"create",fields,editing?"Guardar cambios":"Crear tarea"));
 const f=dlg.querySelector("form");f.dataset.id=t?.id||"";f.dataset.revision=t?.revision||"";
}
function openMember(id){
 const p=s.board.members.find(x=>x.id===id);
 const body=`<div class="fields">${field("Nombre","name",p?.name,"text",(p?.login?"readonly ":"")+"required maxlength=100")}${field("Usuario de acceso","login",p?.login,"text",(p?.login?"readonly ":"")+"required maxlength=140")}
 ${select("Rol de equipo","role",opt("member","Integrante",p?.role)+opt("admin","Administrador",p?.role))}${field("Identidad Azure (usuario o correo)","azure",p?.azure)}</div>`;
 dialog(p?"Editar integrante":"Agregar integrante",form("member",body,p?"Guardar":"Agregar",p?btn("remove-member","Quitar del equipo","",idAttr(id)):""));
}
function openRule(id){
 const r=s.board.rules.find(x=>x.id===id)||{};
 dialog(r.id?"Editar regla":"Nueva regla",form("rule",ruleFields(r),"Guardar regla",btn("preview","Vista previa")+(r.id?btn("remove-rule","Eliminar","",idAttr(id)):"")));
 const f=dlg.querySelector("form");f.dataset.id=r.id||"";adjustRule(f,r.value||"");
}
function ruleBody(f){const b=formData(f);b.priority=Number(b.priority);b.enabled=f.enabled.checked?1:0;if(f.dataset.id)b.id=f.dataset.id;return b}
async function enablePush(){
 if(!isSecureContext||!("PushManager"in window)||!("Notification"in window))throw new Error("Usá un navegador compatible con Web Push en HTTPS o localhost.");
 if(await Notification.requestPermission()!=="granted")throw new Error("El navegador no concedió el permiso. Tus avisos siguen en la bandeja.");
 const reg=await registration(),{key}=await api("/push/key");
 const bytes=Uint8Array.from(atob(key.replace(/-/g,"+").replace(/_/g,"/")),c=>c.charCodeAt(0));
 const sub=await reg.pushManager.getSubscription()||await reg.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:bytes});
 await api("/push/subscribe",{endpoint:sub.endpoint});s.push=true;
}
async function doAction(el){
 const a=el.dataset.act,id=el.dataset.id,t=s.board?.tasks.find(x=>x.id===id);
 if(a==="board-filter"||a==="board-layout"){
    if(a==="board-filter")s.boardFilter=el.dataset.key;
    else s.boardLayout=el.dataset.key;
    render();
    app.querySelector('[data-act="'+a+'"][aria-pressed="true"]')?.focus({preventScroll:true});
    return;
 }
 if(a==="tab"){s.tab=el.dataset.tab;render();return}
 if(a==="toggle-auth"){activation=!activation;render();return}
 if(a==="close"){dlg.close();return}
 if(a==="logout"){await api("/logout",{});await cleanupBrowser();dlg.close();s.user=null;s.board=null;s.inbox=[];s.tab="board";render();return}
 if(a==="inbox"){s.tab="inbox";render();return}
 if(a==="new-team"){dialog("Crear equipo",form("team",field("Nombre del equipo","name","","text","required maxlength=100")+field("Primer sprint","sprint","Trabajo continuo","text","required maxlength=120"),"Crear equipo"));return}
 if(a==="new-task"||a==="task"){taskDialog(t,el.dataset.owner??(s.lane||""));return}
 if(a==="settings-form"){dialog("Planificación y Azure",form("settings",setupFields(s.board.team,s.user.siteAdmin===1)));return}
 if(a==="member"){openMember(id);return}
 if(a==="sprint"){dialog("Nuevo sprint",form("sprint",field("Nombre","name","","text","required maxlength=120")+field("Ruta de iteración de Azure (opcional)","path","","text","maxlength=300"),"Crear sprint"));return}
 if(a==="rule"){openRule(id);return}
 if(a==="preview"){
    const f=dlg.querySelector("form");if(!f.reportValidity())return;const p=await ctl("preview",ruleBody(f));
    const out=f.querySelector("#preview-output");out.hidden=false;out.textContent="Coinciden "+p.count+" tareas. "+p.recipients+" destinatarios. "+p.examples.join(" · ");return
 }
 if(a==="remove-rule"||a==="remove-member"){
    const msg=a==="remove-member"?"La persona perderá acceso y sus tareas quedarán por asignar.":"La regla dejará de ejecutarse. El historial se conserva.";
    dialog(a==="remove-member"?"Quitar integrante":"Eliminar regla",form(a,"<p>"+msg+"</p>","Confirmar"));dlg.querySelector("form").dataset.id=id;return
 }
 if(a==="read"){await api("/inbox/read",{id})}
 if(a==="open-note"){const n=s.inbox.find(x=>x.id===id);s.team=n.team;await api("/inbox/read",{id});s.tab="board";await refresh(true);const task=s.board?.tasks.find(t=>t.id===n.task);if(task){s.sprint=task.sprint;render();taskDialog(task)}return}
 if(a==="push-on"){await enablePush();say("Avisos de escritorio activos.")}
 if(a==="push-off"){await api("/push/unsubscribe",{});await cleanupBrowser();say("Avisos de escritorio desactivados.")}
 if(a==="play"||a==="pause"){await ctl(a,{op:crypto.randomUUID(),id,revision:t.revision});dlg.close();say(a==="play"?"Foco iniciado.":"Foco pausado.")}
 if(a==="retry"){await ctl("retry",{id});dlg.close();say("Solicitud en cola.")}
 if(a==="sync"){const r=await ctl("sync",{});say(r.members+" integrantes, "+r.sprints+" sprints y "+r.tasks+" tareas sincronizadas.")}
 await refresh(true);
 if(el.classList.contains("quick-focus")) {
    const target = Array.from(app.querySelectorAll(".quick-focus")).find(button => button.dataset.id===id);
    (target || app.querySelector(".status-filters [aria-pressed=true]"))?.focus({preventScroll:true});
 }
}
async function submit(f){
 const kind=f.dataset.form,b=formData(f);
 if(kind==="login"||kind==="activate"){
    await api("/"+kind,b);await cleanupBrowser();s.tab="board";await refresh(true);return
 }
 if(kind==="team"){const team=await api("/teams",b);s.team=team.id;s.sprint="";s.tab="board"}
 else if(kind==="create"||kind==="edit"){
    b.priority=Number(b.priority);b.destination=f.azure?.checked?"azure":"local";delete b.azure;
    const payload=JSON.stringify(b);if(f.dataset.payload!==payload){f.dataset.payload=payload;f.dataset.op=crypto.randomUUID()}
    b.op=f.dataset.op;
    if(kind==="edit"){b.id=f.dataset.id;b.revision=Number(f.dataset.revision)}
    await ctl(kind,b);
    const name=s.board.members.find(p=>p.id===b.owner)?.name;say(name?"Tarea guardada · Responsable: "+name:"Tarea guardada sin asignar.");
 }else if(kind==="member"){
    const result=await ctl(kind,b);
    if(result.code){await refresh(true);dialog("Invitación de acceso",`<p>Entregá este código a <b>${e(b.login)}</b> por un canal privado. Vence en 24 horas y solo se puede usar una vez.</p><div class="hint key">${e(result.code)}</div>`);return}
 }else if(kind==="rule"){await ctl(kind,ruleBody(f));say("Regla guardada.")}
 else if(kind==="remove-rule"||kind==="remove-member"){await ctl(kind,{id:f.dataset.id})}
 else {const res=await ctl(kind,b);if(kind==="sprint")s.sprint=res.id}
 dlg.close();await refresh(true);
}
async function guarded(fn,element){if(busy)return;busy=true;if(element)element.disabled=true;try{await fn()}catch(err){error(err)}finally{if(element)element.disabled=false;busy=false}}
document.addEventListener("click",ev=>{const el=ev.target.closest("button[data-act]");if(el)guarded(()=>doAction(el),el)});
document.addEventListener("submit",ev=>{const f=ev.target.closest("form[data-form]");if(f){ev.preventDefault();guarded(()=>submit(f),ev.submitter)}});
document.addEventListener("change",ev=>{
 const el=ev.target;
 if(el.closest('form[data-form="rule"]')&&["trigger","action"].includes(el.name)){adjustRule(el.form);return}
 if(el.name==="teamFilter"){s.team=el.value;s.sprint="";s.lane="";s.person="";s.boardFilter="all";guarded(()=>refresh(true));return}
 const k=({sprintFilter:"sprint",laneFilter:"lane",personFilter:"person",periodFilter:"period"})[el.name];
 if(k){s[k]=el.value;render()}
});
setInterval(()=>{if(!s.board)return;for(const el of document.querySelectorAll("[data-clock]")){const t=s.board.tasks.find(x=>x.id===el.dataset.clock);if(t)el.textContent=secs(t.seconds+(t.started?Math.max(0,Date.now()/1000-s.board.now):0))}},1000);
setInterval(async()=>{if(!s.user||dlg.open||busy||document.hidden)return;try{await refresh()}catch(err){if(err.status===401)error(err);else if(!refreshError){refreshError="Se perdió la conexión. Los datos visibles corresponden a la última actualización.";render()}}},12000);
async function start(){
 try{
    await refresh(true);
    const reg=await registration().catch(()=>null);const sub=await reg?.pushManager?.getSubscription();
    if(sub && typeof Notification!=="undefined" && Notification.permission==="granted"){
        const info=await api("/push/status",{endpoint:sub.endpoint});s.push=!!info.active;render()
    }
    const t=s.board?.tasks.find(t=>t.id===params.get("task"));if(t){s.sprint=t.sprint;render();taskDialog(t)}
 }catch(err){render();if(err.status!==401)error(err)}
}
start();
