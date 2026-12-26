(() => {
    "use strict";
    const ui = HrUI;
    const active = {data:"active",render:value => value ? '<span class="ui-badge">Active</span>' : '<span class="ui-badge ui-badge-pending">Inactive</span>'};
    function link(cell,label,url) {
        const a=document.createElement("a");a.className="ui-action";a.textContent=label;a.href=url;cell.append(a);
    }
    function setup({tableId,url,columns,pageUrl,canEdit=()=>true,actionModule,deleteModule,canDelete=()=>true}) {
        const header=document.querySelector(tableId+" thead tr");
        if(header.children.length===columns.length){const th=document.createElement("th");th.textContent="Actions";header.append(th);}
        columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
            if(canEdit(row))link(cell,"Edit",pageUrl+"/"+row.id+"/edit");
            if(deleteModule && canDelete(row)) cell.append(ui.deleteButton({url:"/admin-records/"+deleteModule+"/"+row.id+"/delete",
                name:row[columns[0].data],reload:()=>ui.reload(table)}));
            if(actionModule) for(const operation of ["status","delete"]){
                const label=operation==="delete"?"Delete":row.active?"Deactivate":"Activate";
                const button=ui.button(label,operation==="delete"?"trash":"power",()=>ui.perform(button,async()=>{
                    const body=new FormData();body.set("originalActive",row.active);
                    await ui.request("/admin-records/"+actionModule+"/"+row.id+"/"+operation,{method:"POST",body});
                    await ui.reload(table);ui.toast("Changes saved.");
                },{title:label+" "+(row[columns[0].data] || "record")+"?",message:operation==="delete"?"Delete this record? Records required by existing transactions cannot be deleted.":label+" this record?",label,danger:operation==="delete" || row.active}),operation==="delete");
                cell.append(button);
            }
        }});
        const table=ui.grid(tableId,url,columns,{pageLength:10,serverSide:tableId==="#organization-grid"});
        return table;
    }
    if(document.getElementById("organization-grid")) {
        const kind=document.getElementById("organization-grid").dataset.kind;
        const picker=document.getElementById("organization-kind");
        picker.onchange=()=>location.assign("/organization/"+picker.value);
        setup({tableId:"#organization-grid",url:params=>"/organization/"+kind+"/data?"+new URLSearchParams({
            draw:params.draw,start:params.start,length:params.length,search:params.search.value,
            sort:["name","code","description","active"][params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),
            columns:[{data:"name"},{data:"code"},{data:"description"},active],pageUrl:"/organization/"+kind,actionModule:"organization"});
    }
    if(document.getElementById("leave-type-grid")) setup({
        tableId:"#leave-type-grid",url:"/leave/types/data",pageUrl:"/leave/types",actionModule:"leave-types",
        columns:[{data:"name"},{data:"code"},{data:"company"},{data:"paid",render:value=>value?"Yes":"No"},active]});
    if(document.getElementById("payroll-components")) setup({
        tableId:"#payroll-components",url:"/payroll/components",pageUrl:"/payroll",actionModule:"components",
        columns:[{data:"name"},{data:"code"},{data:"kind"},{data:"calculation"},active]});
    if(document.getElementById("performance-kpis")) setup({
        tableId:"#performance-kpis",url:"/performance/kpis",pageUrl:"/performance",actionModule:"kpis",
        columns:[{data:"title"},{data:"department"},{data:"unit"},{data:"target"},{data:"weightage"},{data:"frequency"},active]});
    if(document.getElementById("candidate-grid")) setup({
        tableId:"#candidate-grid",url:"/enterprise/candidates",pageUrl:"/enterprise/recruitment",deleteModule:"candidates",
        columns:[{data:"name"},{data:"email"},{data:"status"},{data:"createdUtc",render:(value,type)=>type==="display"?new Date(value).toLocaleDateString():value}]});
    if(document.getElementById("hr-request-table")) setup({
        tableId:"#hr-request-table",url:"/enterprise/requests",pageUrl:"/enterprise/hr",canEdit:row=>row.status==="Open",
        deleteModule:"hr-requests",canDelete:row=>row.status==="Open",
        columns:[{data:"category"},{data:"subject"},{data:"priority"},{data:"status"}]});
    if(document.getElementById("leave-grid")) {
        const summary=document.getElementById("leave-balances");
        ui.request("/leave/balances").then(balances=>{
            summary.textContent=balances.map(balance=>balance.name+": "+balance.balance+" available").join(" · ");
        }).catch(error=>{summary.textContent=error.message;});
        const table=ui.grid("#leave-grid","/leave/applications",[{data:"leaveType"},{data:"startDate"},{data:"endDate"},{data:"requestedDays"},{data:"reason"},{data:"status"},
            {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                if(row.status!=="Pending")return;
                link(cell,"Edit","/leave/"+row.id+"/edit");
                const button=ui.button("Cancel","close",()=>ui.perform(button,async()=>{
                    await ui.request("/leave/applications/"+row.id+"/cancel",{method:"POST"});
                    await ui.reload(table);ui.toast("Leave application cancelled.");
                },{title:"Cancel leave application?",message:"The application will be marked as cancelled and kept in your leave history.",label:"Cancel application",danger:true}),true);
                cell.append(button);
            }}],{pageLength:10});
    }
    if(document.getElementById("attendance-request-grid")) {
        const table=ui.grid("#attendance-request-grid","/attendance/admin/requests",[{data:"employeeName"},{data:"type"},{data:"requestDate"},{data:"reason"},{data:"status"},
                {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                    if(row.status!=="Pending")return;
                    link(cell,"Edit","/attendance/admin/management/"+row.id+"/edit");
                    for(const [label,decision,icon] of [["Approve","Approved","check"],["Reject","Rejected","close"]]){
                        const button=ui.button(label,icon,()=>ui.perform(button,async()=>{
                            const body=new FormData();body.set("decision",decision);
                            await ui.request("/attendance/admin/requests/"+row.id+"/decision",{method:"POST",body});
                            await ui.reload(table);ui.toast("Request "+decision.toLowerCase()+".");
                        },{title:label+" attendance request?",message:"This decision will be recorded against the selected request.",label,danger:decision==="Rejected"}),decision==="Rejected");
                        cell.append(button);
                    }
                    cell.append(ui.deleteButton({url:"/admin-records/attendance-requests/"+row.id+"/delete",name:"attendance request",
                        reload:()=>ui.reload(table),message:"The pending request from "+row.employeeName+" will be permanently deleted."}));
                }}],{pageLength:10});
    }
    if(document.getElementById("work-table")) {
        const admin=document.getElementById("work-table").dataset.admin==="true";
        const table=ui.grid("#work-table","/work/tasks",[
            {data:"title"},{data:"priority"},{data:"dueDate"},{data:"progress"},{data:"status"},
            {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                if(!admin)return;
                link(cell,"Edit","/work/"+row.id+"/edit");
                if(row.status==="Pending")cell.append(ui.deleteButton({url:"/admin-records/tasks/"+row.id+"/delete",name:row.title,reload:()=>ui.reload(table),
                    message:"Tasks with progress, comments, files, approvals or subtasks cannot be deleted. Task history is retained."}));
            }}
        ],{pageLength:10});
    }
})();
