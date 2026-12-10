self.addEventListener("install",event=>event.waitUntil(self.skipWaiting()));
self.addEventListener("activate",event=>event.waitUntil(self.clients.claim()));
self.addEventListener("push",event=>event.waitUntil((async()=>{
    const sub=await self.registration.pushManager.getSubscription();
    if(!sub)return;
    const post=(path,body)=>fetch("/api/push/"+path,{method:"POST",credentials:"same-origin",cache:"no-store",headers:{"Content-Type":"application/json","X-Octopus":"board"},body:JSON.stringify(body)});
    for(;;){
        const response=await post("notices",{endpoint:sub.endpoint});
        if(!response.ok)return;
        const notes=await response.json();
        for(const note of notes){
            await self.registration.showNotification("Octopus",{body:note.message,icon:"/icon-192.png",tag:note.id,
                data:{team:note.team,task:note.task}});
            if(!(await post("ack",{endpoint:sub.endpoint,id:note.id})).ok)return;
        }
        if(notes.length<50)return;
    }
})()));
self.addEventListener("notificationclick",event=>event.waitUntil((async()=>{
    event.notification.close();
    const url=new URL("/",self.location.origin);
    url.searchParams.set("team",event.notification.data?.team||"");
    if(event.notification.data?.task)url.searchParams.set("task",event.notification.data.task);
    const windows=await self.clients.matchAll({type:"window",includeUncontrolled:true});
    if(windows.length){await windows[0].navigate(url.href);await windows[0].focus();}
    else await self.clients.openWindow(url.href);
})()));
