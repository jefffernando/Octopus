export const e=v=>String(v??"").replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const shapes={board:'<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M9 4v16m6-16v16"/>',
 agenda:'<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M7 3v4m10-4v4M3 10h18m-14 4h5"/>',
 focus:'<circle cx="12" cy="12" r="9"/><path d="m10 8 6 4-6 4z"/>',metrics:'<path d="M3 4v16h18M7 15v-4m5 4V7m5 8v-6"/>',
 rules:'<circle cx="6" cy="5" r="2"/><circle cx="18" cy="12" r="2"/><circle cx="6" cy="19" r="2"/><path d="M6 7v10m0-7c0 2 4 2 10 2"/>',
 settings:'<path d="M3 6h6m4 0h8M3 12h12m4 0h2M3 18h3m4 0h11"/><circle cx="11" cy="6" r="2"/><circle cx="17" cy="12" r="2"/><circle cx="8" cy="18" r="2"/>',
 inbox:'<path d="m3 14 3-9h12l3 9v5H3zM3 14h5l2 3h4l2-3h5"/>',plus:'<path d="M12 5v14M5 12h14"/>',
 exit:'<path d="M10 5H4v14h6m4-11 4 4-4 4m-6-4h10"/>',close:'<path d="m6 6 12 12M6 18 18 6"/>',sync:'<path d="M20 8a8 8 0 0 0-14-2L3 9m0-5v5h5m-4 7a8 8 0 0 0 14 2l3-3m0 5v-5h-5"/>'};
Object.assign(shapes, {
    play: '<path d="m8 5 11 7-11 7z" fill="currentColor" stroke-width="1"/>',
    pause: '<path d="M8 5v14m8-14v14" stroke-width="3.5"/>',
    users: '<circle cx="9" cy="8" r="3"/><path d="M3 20v-2a6 6 0 0 1 12 0v2m2-14a3 3 0 0 1 0 6m1 2a5 5 0 0 1 3 5"/>',
    sprint: '<path d="m13 2-8 12h6l-1 8 9-13h-6l1-7Z"/>',
    clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
    list: '<path d="M8 6h12M8 12h12M8 18h12"/><circle cx="4" cy="6" r=".7"/><circle cx="4" cy="12" r=".7"/><circle cx="4" cy="18" r=".7"/>',
    down: '<path d="m7 10 5 5 5-5"/>',
    building: '<path d="M3 21h18M5 21V6l10-3v18m0-11h4v11M8 9v1m3-2v1m-3 4v1m3-2v1"/>',
    bell: '<path d="M5 17c2-2 2-4 2-8a5 5 0 0 1 10 0c0 4 0 6 2 8H5Zm5 3a2.5 2.5 0 0 0 4 0"/>',
    layers: '<path d="m12 3 9 5-9 5-9-5 9-5Zm-8 9 8 5 8-5m-16 4 8 5 8-5"/>',
    link: '<path d="m10 14 4-4m-6 3-1 1a3 3 0 0 0 4 4l2-2m-2-8 2-2a3 3 0 1 1 4 4l-1 1"/>',
    check: '<path d="m5 12 4 4 10-10"/>',
    unassigned: '<circle cx="10" cy="8" r="3"/><path d="M3 20v-2a7 7 0 0 1 11-5m2 4h6m-3-3v6"/>',
    filter: '<path d="M4 7h16M7 12h10m-7 5h4"/>'
});
export const icon=k=>'<svg class="ico" aria-hidden="true" viewBox="0 0 24 24">'+(shapes[k]||"")+'</svg>';
export const btn=(act,label,css="",attrs="",ic="")=>`<button type="button" class="${css}" data-act="${act}" ${attrs}>${ic?icon(ic):""}${e(label)}</button>`;
export const opt=(v,label,sel)=>`<option value="${e(v)}"${String(v)===String(sel)?" selected":""}>${e(label)}</option>`;
export const field=(label,name,value="",type="text",extra="")=>`<label>${e(label)}<input type="${type}" name="${name}" value="${e(value)}" ${extra}></label>`;
export const select=(label,name,options)=>`<label>${e(label)}<select name="${name}">${options}</select></label>`;
export function avatar(name) {
    const words = (name || "?").trim().split(/\s+/u);
    const initials = [words[0], ...(words.length > 1 ? [words.at(-1)] : [])].map(word => Array.from(word)[0]).join("");
    const tone = Array.from(name || "").reduce((hash, letter) => (hash * 31 + letter.codePointAt(0)) >>> 0, 0) % 8;
    return `<span class="avatar tone-${tone}" aria-hidden="true">${e(initials.toLocaleUpperCase("es"))}</span>`;
}
export const states={open:"Abierta",active:"En curso",blocked:"Bloqueada",done:"Completada"};
export const prio={1:"Alta",2:"Media",3:"Baja"};
export const tabs={board:"Tablero",agenda:"Agenda",focus:"Mi foco",metrics:"Medición",rules:"Reglas",settings:"Equipo"};
export const trig={play:"Al iniciar foco",priority:"Al cambiar prioridad",schedule:"Por horario"};
export const acts={notify:"Avisar al responsable",status:"Cambiar estado local",azureState:"Cambiar estado en Azure",digest:"Enviar resumen personal"};
export const pub={pending:"En cola",working:"Publicando",linked:"Vinculada",failed:"Requiere atención",uncertain:"Por confirmar",reconcile:"Consultando Azure"};
export const choices=(map,value)=>Object.entries(map).map(([k,v])=>opt(k,v,value)).join("");
export const secs=s=>{s=Math.max(0,Math.floor(s));return [Math.floor(s/3600),Math.floor(s/60)%60,s%60].map(n=>String(n).padStart(2,"0")).join(":")};
export const duration=m=>{m=Math.max(0,Math.round(m));return m<60?m+" min":Math.floor(m/60)+" h"+(m%60?" "+m%60+" min":"")};
export const when=n=>new Intl.DateTimeFormat("es",{dateStyle:"short",timeStyle:"short",timeZone:"UTC"}).format(n*1000)+" UTC";
export const idAttr=id=>'data-id="'+e(id)+'"';
export const empty=(title,text="")=>`<div class="empty"><h3>${e(title)}</h3>${text?`<p class="sub">${e(text)}</p>`:""}</div>`;
export const heading=(title,sub,buttons="")=>`<div class="heading"><div><h1>${e(title)}</h1><p class="sub">${e(sub)}</p></div>${buttons}</div>`;
export const formData=form=>{const obj=Object.fromEntries(new FormData(form));for(const el of form.querySelectorAll('input[type="number"],select[data-number]'))obj[el.name]=Number(el.value);return obj};
export async function api(path,body){
    const options={credentials:"same-origin",cache:"no-store",headers:{"Accept":"application/json"}};
    if(body!==undefined){options.method="POST";Object.assign(options.headers,{"Content-Type":"application/json","X-Octopus":"board"});options.body=JSON.stringify(body)}
    const res=await fetch("/api"+path,options);
    if(!res.ok){const json=await res.json().catch(()=>null);const err=new Error(json?.error||(res.status===401?"Iniciá sesión para continuar.":"No se pudo completar la solicitud ("+res.status+")."));err.status=res.status;throw err}
    return res.status===204?null:res.json();
}
