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
                    label:reset?"Approve reset":"Save changes",danger:reset}:null);
            });
        });
    }
    if(kind) {
        const fields=kind==="employees"?["name","jobRole","department","designation","office","shift","registered"]:["name","employees"];
        const text=DataTable.render.text();
        const columns=fields.map(data=>({data,render:text}));
        if(kind==="employees"){
            columns[0].render=(value,type,row)=>type==="display"?"<strong>"+text.display(value)+"</strong><br><small>"+text.display(row.email)+"</small>":value;
            columns[6].render=(value,type)=>type==="display"?'<span class="ui-badge'+(value?'':' ui-badge-pending')+'">'+(value?"Registered":"Pending")+'</span>':value;
        }
        columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
            const edit=document.createElement("a"); edit.href="/attendance/"+kind+"/"+row.id+"/edit";edit.className="ui-action";edit.textContent="Edit";cell.append(edit);
            if(kind!=="employees") {
                cell.append(ui.deleteButton({url:"/admin-records/job-roles/"+row.id+"/delete",name:row.name,reload:()=>ui.reload(table),
                    message:"Job roles assigned to active or archived employees cannot be deleted."}));
                return;
            }
            const manual=document.createElement("a");manual.href="/attendance/manual?employeeId="+row.id;
            manual.className="ui-action";manual.append(ui.icon("clock"),document.createTextNode("Attendance"));cell.append(manual);
            if(canRemove) {
                cell.append(ui.deleteButton({url:"/attendance/employees/"+row.id+"/remove",name:row.name,reload:()=>ui.reload(table),
                    body:()=>{const body=new FormData();body.set("revision",row.revision);return body;},
                    done:"Employee removed. Attendance history is retained.",
                    message:"The employee will leave the active directory and future attendance will stop. Past attendance records are retained."}));
            }
        }});
        table=ui.grid("#staff-grid",kind!=="employees"?"/attendance/roles/data":params=>"/attendance/"+kind+"/data?"+new URLSearchParams({draw:params.draw,start:params.start,length:params.length,
            search:params.search.value,sort:fields[params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),columns,{serverSide:kind==="employees",pageLength:10});
        table.on("xhr",(_,settings,result)=>{
            canRemove=result.canRemove===true;
        });
        if(kind==="employees") ui.tableTools(table,async()=>{
            const order=table.order()[0];
            const result=await ui.request("/attendance/employees/data?"+new URLSearchParams({export:true,search:table.search(),
                sort:fields[order?.[0]] || "name",descending:order?.[1]==="desc"}));
            return result.data;
        });
    } else if(!node)wireForms(document.querySelector("main"),location.pathname);
})();

