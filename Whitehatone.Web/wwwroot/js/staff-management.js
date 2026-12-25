(() => {
    "use strict";
    const ui=HrUI, node=document.getElementById("staff-grid"), kind=node?.dataset.managed;
    let table, canRemove=false, editor;
    function wireForms(container,url) {
        container.querySelectorAll("form[method=post]").forEach(form=>{
            if(form.dataset.ajaxBound)return;
            form.dataset.ajaxBound="true";
            const destination=form.getAttribute("action") || url || location.pathname;
            const reset=destination.endsWith("/reset-face"),updating=reset || destination.endsWith("/edit");
            const back=form.querySelector('a[href="/attendance/employees"],a[href="/attendance/roles"]');
            if(editor && container===editor.querySelector(".modal-body"))back?.addEventListener("click",event=>{event.preventDefault();bootstrap.Modal.getOrCreateInstance(editor).hide();});
            form.addEventListener("submit",event=>{
                event.preventDefault();
                if(!form.reportValidity())return;
                ui.perform(form,async()=>{
                    const result=await ui.request(destination,{method:"POST",body:ui.formData(form)});
                    ui.toast(result.message || "Changes saved.");
                    if(table){bootstrap.Modal.getOrCreateInstance(editor).hide();await ui.reload(table);}
                    else if(updating){await refreshStandalone(url || location.pathname);}
                    else {form.reset();}
                },updating?{title:reset?"Reset face enrollment?":"Update this record?",message:reset?
                    "The employee will need to enroll their face again. The reset reason will be recorded.":"Review the changes before saving this record.",
                    label:reset?"Approve reset":"Save changes",danger:reset}:null);
            });
        });
    }
    async function fragment(url) {
        const response=await fetch(url,{headers:{"X-Requested-With":"XMLHttpRequest",Accept:"text/html"}});
        if(!response.ok || response.redirected)throw Error(response.status===403?"You do not have access to this editor.":"The editor is unavailable. Check your session and retry.");
        const parsed=new DOMParser().parseFromString(await response.text(),"text/html");
        const content=parsed.querySelector("section.staff");
        if(!content)throw Error("The editor could not be loaded.");
        return content;
    }
    async function refreshStandalone(url) {
        const content=await fragment(url);
        document.querySelector("section.staff").replaceWith(content);
        wireForms(content,url);ui.decorate(content);
    }
    async function open(url) {
        if(!editor) {
            editor=document.createElement("div");editor.className="modal fade";editor.id="staff-editor";editor.tabIndex=-1;
            editor.setAttribute("aria-labelledby","staff-editor-title");
            editor.innerHTML='<div class="modal-dialog modal-lg modal-dialog-scrollable"><div class="modal-content"><div class="modal-header"><h2 id="staff-editor-title">Employee details</h2><button class="btn-close" type="button" data-bs-dismiss="modal" aria-label="Close"></button></div><div class="modal-body"></div></div></div>';
            document.querySelector("#overview > main").append(editor);
        }
        const body=editor.querySelector(".modal-body");
        body.textContent="Loading…";bootstrap.Modal.getOrCreateInstance(editor).show();
        try {
            const content=await fragment(url);
            editor.querySelector("h2").textContent=(url.endsWith("/add")?"Add ":"Edit ")+(url.includes("/roles/")?"job role":"employee");
            content.querySelector(".heading")?.remove();
            body.replaceChildren(content);wireForms(body,url);ui.decorate(body);
        } catch(error) {body.textContent=error.message;}
    }
    document.querySelectorAll("[data-staff-editor]").forEach(link=>{
        link.addEventListener("click",event=>{event.preventDefault();ui.perform(link,()=>open(link.href));});
    });
    if(kind) {
        const fields=kind==="employees"?["name","jobRole","department","designation","office","shift","registered"]:["name","employees"];
        const text=DataTable.render.text();
        const columns=fields.map(data=>({data,render:text}));
        if(kind==="employees"){
            columns[0].render=(value,type,row)=>type==="display"?"<strong>"+text.display(value)+"</strong><br><small>"+text.display(row.email)+"</small>":value;
            columns[6].render=(value,type)=>type==="display"?'<span class="ui-badge'+(value?'':' ui-badge-pending')+'">'+(value?"Registered":"Pending")+'</span>':value;
        }
        columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
            cell.append(ui.button("Edit","edit",()=>open("/attendance/"+kind+"/"+row.id+"/edit")));
            if(kind!=="employees")return;
            const manual=document.createElement("a");manual.href="/attendance/manual?employeeId="+row.id;
            manual.className="ui-action";manual.append(ui.icon("clock"),document.createTextNode("Attendance"));cell.append(manual);
            if(canRemove) {
                const remove=ui.button("Archive","archive",()=>ui.perform(remove,async()=>{
                    const body=new FormData();body.set("revision",row.revision);
                    await ui.request("/attendance/employees/"+row.id+"/remove",{method:"POST",body});
                    await ui.reload(table);ui.toast("Employee archived. Attendance history is retained.");
                },{title:"Archive "+row.name+"?",message:"The employee will leave the active directory and future attendance will stop. Past attendance records are retained.",label:"Archive employee",danger:true}),true);
                cell.append(remove);
            }
        }});
        table=ui.grid("#staff-grid",params=>"/attendance/"+kind+"/data?"+new URLSearchParams({draw:params.draw,start:params.start,length:params.length,
            search:params.search.value,sort:fields[params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),columns,{serverSide:kind==="employees"});
        table.on("xhr",(_,settings,result)=>{
            canRemove=result.canRemove===true;
            const heading=document.getElementById("staff-directory-title");
            if(heading && result.recordsTotal!=null)heading.textContent="Employee directory ("+result.recordsTotal+")";
        });
        ui.tableTools(table,kind==="employees"?async()=>{
            const order=table.order()[0];
            const result=await ui.request("/attendance/employees/data?"+new URLSearchParams({export:true,search:table.search(),
                sort:fields[order?.[0]] || "name",descending:order?.[1]==="desc"}));
            return result.data;
        }:null);
    } else if(!node)wireForms(document.querySelector("main"),location.pathname);
})();

