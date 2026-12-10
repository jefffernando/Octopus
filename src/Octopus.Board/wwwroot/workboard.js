import { avatar, btn, duration, e, icon, idAttr, opt, states } from "./ui.js";

const filters = [
    ["all", "Abiertas"],
    ["focus", "En foco"],
    ["blocked", "Bloqueadas"]
];
const publications = {
    pending: "Por publicar", working: "Publicando", reconcile: "Consultando Azure",
    linked: "Azure", failed: "Revisar Azure", uncertain: "Comprobar Azure"
};
const day = 86400;
const shortDate = new Intl.DateTimeFormat("es-UY", { day: "numeric", month: "short", timeZone: "UTC" });
const quantity = (n, one, many) => `${n} ${n === 1 ? one : many}`;

function activity(tasks, now) {
    const today = Math.floor(now / day);
    const series = Array.from({ length: 7 }, (_, i) => ({
        date: new Date((today - 6 + i) * day * 1000), count: 0
    }));
    for (const task of tasks) {
        const offset = Math.floor(task.created / day) - today + 6;
        if (offset >= 0 && offset <= 6) series[offset].count++;
    }
    const ceiling = Math.max(1, ...series.map(d => d.count));
    const points = series.map((d, i) => [4 + 39 * i, 52 - 44 * d.count / ceiling]);
    const path = points.map(([x,y], i) => `${i ? "L" : "M"}${x} ${y}`).join(" ");
    const total = series.reduce((sum, d) => sum + d.count, 0);
    const desc = series.map(d => `${shortDate.format(d.date)}: ${d.count}`).join(", ");
    return `<figure class="activity">
        <figcaption><span>Tareas creadas</span><span>7 días</span></figcaption>
        <div class="chart-body"><strong>${total}</strong>
        <svg viewBox="0 0 244 56" preserveAspectRatio="none" role="img" aria-label="${e(desc)}">
            <defs><linearGradient id="activity-fill" x1="0" x2="0" y1="0" y2="1" gradientUnits="objectBoundingBox"><stop stop-color="#9392ff" stop-opacity=".40"/><stop offset="1" stop-color="#9392ff" stop-opacity=".02"/></linearGradient></defs>
            <path class="chart-grid" d="M0 10H244M0 31H244M0 52H244"/>
            <path fill="url(#activity-fill)" d="${path} L238 55 H4 Z"/>
            <path class="chart-line" d="${path}"/>
            ${points.map(([x,y],i) => `<circle cx="${x}" cy="${y}" r="${i === 6 ? 3.3 : 2}"><title>${e(shortDate.format(series[i].date))} · ${quantity(series[i].count,"tarea","tareas")}</title></circle>`).join("")}
        </svg></div><div class="chart-dates"><span>${e(shortDate.format(series[0].date))}</span><span>Hoy</span></div>
    </figure>`;
}

function taskCard(task, remaining, currentUser, compact = false) {
    const status = task.started ? "focus" : task.status;
    const name = task.started ? "En foco" : states[task.status];
    const remote = task.publication === "linked" && task.workId ? "Azure #" + task.workId : publications[task.publication];
    const priority = { 1: "Alta", 2: "Media", 3: "Baja" }[task.priority];
    const canFocus = task.owner === currentUser && ["open", "active"].includes(task.status);
    const action = task.started ? "pause" : "play";
    const focusLabel = task.started ? "Pausar foco" : "Iniciar foco";
    return `<div class="ticket-unit${canFocus ? " has-quick" : ""}"><button type="button" data-act="task" ${idAttr(task.id)} class="ticket ticket-${status}${compact ? " ticket-compact" : ""}">
        <span class="ticket-meta"><span class="rank rank-${task.priority}" title="Prioridad ${e(priority)}">
        <span class="rank-bars" aria-hidden="true"><i></i><i></i><i></i></span>P${task.priority}</span>
        <span class="ticket-time" title="Tiempo restante estimado">${icon("clock")}${e(duration(remaining(task)))}</span></span>
        <span class="ticket-title" id="ticket-title-${e(task.id)}">${e(task.title)}</span>
        <span class="ticket-footer"><span class="ticket-state"><i aria-hidden="true"></i>${e(name)}</span>
        ${remote ? `<span class="ticket-remote">${icon("link")}${e(remote)}</span>` : ""}</span>
    </button>${canFocus ? `<button type="button" class="quick-focus ${action}" data-act="${action}" ${idAttr(task.id)} aria-label="${focusLabel}" aria-describedby="ticket-title-${e(task.id)}" title="${focusLabel}">${icon(action)}</button>` : ""}</div>`;
}

const addTask = (person, name) => `<button class="lane-add" type="button" data-act="new-task" data-owner="${e(person)}" aria-label="Crear tarea" title="${e(name ? "Crear tarea para " + name : "Crear tarea")}">${icon("plus")}</button>`;

export function workboard(s, { all, open, remaining, sort, band }) {
    const { team, sprints, members, now } = s.board;
    const completed = all.filter(t => t.status === "done");
    const scope = open.filter(t => !s.lane || t.owner === s.lane);
    const percent = all.length ? Math.round(100 * completed.length / all.length) : 0;
    const bands = [
        { name: "Crítica", range: `Desde ${team.red} h`, tone: "critical" },
        { name: "Atención", range: `${team.amber} a <${team.red} h`, tone: "watch" },
        { name: "Reciente", range: `Menos de ${team.amber} h`, tone: "recent" }
    ];
    const chosen = s.boardFilter;
    const layout = s.boardLayout || (matchMedia("(max-width: 700px)").matches ? "list" : "matrix");
    const matches = (t, key) => key === "all" || (key === "focus" ? !!t.started : t.status === "blocked");
    const visible = scope.filter(t => matches(t, chosen)).sort(sort);
    const lanes = members.filter(p => !s.lane || p.id === s.lane);
    const unassigned = visible.filter(t => !t.owner);
    const owners = new Map(members.map(p => [p.id, p.name]));
    const filterButtons = filters.map(([key, text]) =>
        `<button type="button" data-act="board-filter" data-key="${key}" aria-pressed="${chosen === key}">${e(text)} <span>${scope.filter(t => matches(t, key)).length}</span></button>`).join("");
    const layoutButton = (key, title, shape) =>
        `<button type="button" data-act="board-layout" data-key="${key}" aria-label="${title}" title="${title}" aria-pressed="${layout === key}">${icon(shape)}</button>`;

    function matrix() {
        const byOwner = new Map(lanes.map(p => [p.id, [[], [], []]]));
        for (const t of visible) byOwner.get(t.owner)?.[band(t)].push(t);
        const head = lanes.map(p => {
            const total = byOwner.get(p.id).reduce((sum, entries) => sum + entries.length, 0);
            return `<th scope="col"><div class="lane-head">${avatar(p.name)}<span class="lane-name">${e(p.name)}<small>${quantity(total,"tarea","tareas")}</small></span>${addTask(p.id,p.name)}</div></th>`;
        }).join("");
        const rows = bands.map((b,i) => `<tr class="band-${b.tone}"><th class="axis" scope="row"><span class="band-label"><i aria-hidden="true"></i>${b.name}</span><small>${e(b.range)}</small></th>
            ${lanes.map(p => `<td><div class="ticket-stack">${byOwner.get(p.id)[i].map(t => taskCard(t,remaining,s.user.id)).join("")}</div></td>`).join("")}</tr>`).join("");
        return `<div class="matrix-scroll" role="region" aria-label="Tablero por responsable" tabindex="0"><table class="matrix"><colgroup><col class="band-col">${lanes.map(() => '<col class="person-col">').join("")}</colgroup><thead><tr><th class="axis" scope="col">${icon("layers")} Antigüedad</th>${head}</tr></thead><tbody>${rows}</tbody></table></div>`;
    }

    function list() {
        const assigned = visible.filter(t => t.owner);
        if (!assigned.length) return '<div class="board-empty">Sin tareas asignadas para esta selección.</div>';
        return `<div class="task-list">${bands.map((b,i) => {
            const items = assigned.filter(t => band(t) === i);
            if (!items.length) return "";
            return `<section class="list-band band-${b.tone}"><h3><span class="band-label"><i></i>${b.name}</span><small>${e(b.range)}</small></h3>
                ${items.map(t => `<div class="list-item">${taskCard(t,remaining,s.user.id,true)}<span class="list-person">${avatar(owners.get(t.owner))}${e(owners.get(t.owner))}</span></div>`).join("")}</section>`;
        }).join("")}</div>`;
    }

    const done = completed.filter(t => !s.lane || t.owner === s.lane);
    return `<section class="board-head">
        <div class="board-identity"><div class="sprint-picker">${icon("sprint")}<select name="sprintFilter" aria-label="Sprint">${sprints.map(sp=>opt(sp.id,sp.name,s.sprint)).join("")}</select>${icon("down")}</div>
        <h1>Tablero de equipo</h1><div class="board-team">${icon("users")}${e(team.name)}<span>·</span>${quantity(members.length,"integrante","integrantes")}</div></div>
        <div class="sprint-progress"><span>Progreso del sprint</span><strong>${percent}<small>%</small></strong><progress max="100" value="${percent}" aria-label="Progreso del sprint"></progress><small>${completed.length} de ${quantity(all.length,"tarea completada","tareas completadas")}</small></div>
        ${activity(all,now)}
    </section>
    <section class="workspace-board" aria-label="Trabajo del sprint"><header class="board-tools">
        <div class="status-filters" role="group" aria-label="Estado de las tareas">${filterButtons}</div>
        <div class="board-actions"><label class="person-picker">${icon("users")}<select aria-label="Responsable" name="laneFilter">${opt("","Todo el equipo",s.lane)}${members.map(p=>opt(p.id,p.name,s.lane)).join("")}</select>${icon("down")}</label>
        <div class="layout-switch" role="group" aria-label="Presentación del tablero">${layoutButton("matrix","Vista por columnas","board")}${layoutButton("list","Vista de lista","list")}</div>
        ${btn("new-task","Crear tarea","primary","","plus")}</div></header>
        ${layout === "matrix" ? matrix() : list()}
    </section>
    <section class="backlog"><div class="backlog-head"><h2>${icon("unassigned")} Por asignar <span>${unassigned.length}</span></h2>${!s.lane ? addTask("","") : ""}</div>
       ${unassigned.length ? unassigned.map(t => `<div class="backlog-row">${btn("task",t.title,"link",idAttr(t.id))}<span>${duration(remaining(t))}</span></div>`).join("") : '<p class="backlog-empty">Sin tareas pendientes de asignación en esta vista.</p>'}</section>
    <details class="backlog finished"><summary>${icon("check")} Completadas <span>${done.length}</span>${icon("down")}</summary>${done.map(t => `<div class="backlog-row">${btn("task",t.title,"link",idAttr(t.id))}</div>`).join("") || '<p class="backlog-empty">Sin tareas completadas en esta selección.</p>'}</details>`;
}