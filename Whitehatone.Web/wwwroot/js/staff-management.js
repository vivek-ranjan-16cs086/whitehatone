(() => {
    "use strict";
    const ui=HrUI, node=document.getElementById("staff-grid"), kind=node?.dataset.managed;
    let table, canRemove=false;
    function wireForms(container,url) {
        container.querySelectorAll("form[method=post]").forEach(form=>{
            if(form.dataset.ajaxBound)return;
            form.dataset.ajaxBound="true";
            const destination=form.getAttribute("action") || url || location.pathname;
            const reset=destination.endsWith("/reset-face"),updating=reset || destination.endsWith("/edit");
            form.addEventListener("submit",event=>{
                event.preventDefault();
                if(!form.reportValidity())return;
                ui.perform(form,async()=>{
                    const result=await ui.request(destination,{method:"POST",body:ui.formData(form)});
                    ui.toast(result.message || "Changes saved.");
                    if(reset) location.reload();
                    else location.assign(destination.includes("/roles/") ? "/attendance/roles" : "/attendance/employees");
                },updating?{title:reset?"Reset face enrollment?":"Update this record?",message:reset?
                    "The employee will need to enroll their face again. The reset reason will be recorded.":"Review the changes before saving this record.",
                    label:reset?"Approve reset":"Save changes"}:null);
            });
        });
    }
    const access=document.getElementById("employee-access-role");
    access?.addEventListener("submit",event=>{
        event.preventDefault();
        ui.perform(access,async()=>{
            const roleId=Number(access.elements.roleId.value)||null;
            await ui.request(access.dataset.url,{method:"POST",headers:{"Content-Type":"application/json"},
                body:JSON.stringify({roleId,current:JSON.parse(access.dataset.current)})});
            access.dataset.current=JSON.stringify(roleId?[roleId]:[]);
            access.querySelector("[data-role-note]")?.remove();
            ui.toast("Access role saved.");
        },{title:"Change access role?",message:"This employee's admin access will follow the selected role.",label:"Yes, change it"});
    });
    if(kind) {
        const fields=kind==="employees"?["name","jobRole","department","designation","office","shift","registered","joined","active"]:["name","employees"];
        const text=DataTable.render.text();
        const columns=fields.map(data=>({data,render:text}));
        if(kind==="employees"){
            columns[0].render=(value,type,row)=>type==="display"?"<strong>"+text.display(value)+"</strong><br><small>"+text.display(row.email)+"</small>":value;
            columns[6].render=(value,type)=>type==="display"?'<span class="ui-status'+(value?'':' ui-status-wait')+'">'+(value?"Registered":"Pending")+'</span>':value;
            columns[7].render=ui.when;
            columns[8]={data:"active",render:value=>value?"Active":"Inactive",createdCell:(cell,_,row)=>cell.replaceChildren(ui.status(row.active))};
            // The rest is on the page of the employee; Column visibility can still switch these on.
            for(const index of [3,4,5,6,7])columns[index].visible=false;
        }
        columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
            if(kind==="employees"){const view=document.createElement("a");view.href="/attendance/employees/"+row.id+"/view";view.className="ui-action";view.textContent="View";cell.append(view);}
            if(row.active===false)return;
            const edit=document.createElement("a"); edit.href="/attendance/"+kind+"/"+row.id+"/edit";edit.className="ui-action";edit.textContent="Edit";if(ui.can("Edit"))cell.append(edit);
            if(kind!=="employees") {
                if(ui.can("Delete"))cell.append(ui.deleteButton({url:"/admin-records/job-roles/"+row.id+"/delete",reload:()=>ui.reload(table)}));
                return;
            }
            if(canRemove) {
                cell.append(ui.deleteButton({url:"/attendance/employees/"+row.id+"/remove",reload:()=>ui.reload(table),
                    body:()=>{const body=new FormData();body.set("revision",row.revision);return body;},
                    done:"Employee removed. Attendance history is retained."}));
            }
        }});
        table=ui.grid("#staff-grid",kind!=="employees"?"/attendance/roles/data":params=>"/attendance/"+kind+"/data?"+new URLSearchParams({draw:params.draw,start:params.start,length:params.length,
            search:params.search.value,date:params.date,sort:fields[params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),columns,{serverSide:kind==="employees",date:kind==="employees" && "joined",
            tools:kind!=="employees"?{}:{loadRows:async params=>{
                const result=await ui.request("/attendance/employees/data?"+new URLSearchParams({export:true,search:table.search(),date:params.date,
                    sort:fields[params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}));
                return result.data;
            }}});
        table.on("xhr",(_,settings,result)=>{
            canRemove=result.canRemove===true;
        });
    } else if(!node)wireForms(document.querySelector("main"),location.pathname);
})();

