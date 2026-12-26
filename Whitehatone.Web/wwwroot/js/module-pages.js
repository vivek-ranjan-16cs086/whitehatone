(() => {
    "use strict";
    const ui = HrUI;
    const active = {data:"active",render:value => value ? "Active" : "Inactive"};
    const status = {data:"status",render:ui.statusText};
    function link(cell,label,url) {
        const a=document.createElement("a");a.className="ui-action";a.textContent=label;a.href=url;cell.append(a);
    }
    function setup({tableId,url,columns,pageUrl,canEdit=()=>true,actionModule,deleteModule,canDelete=()=>true,date}) {
        const header=document.querySelector(tableId+" thead tr");
        if(header.children.length===columns.length){const th=document.createElement("th");th.textContent="Actions";header.append(th);}
        columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
            if(ui.can("Edit") && canEdit(row))link(cell,"Edit",pageUrl+"/"+row.id+"/edit");
            if(deleteModule && ui.can("Delete") && canDelete(row)) cell.append(ui.deleteButton({url:"/admin-records/"+deleteModule+"/"+row.id+"/delete",reload:()=>ui.reload(table)}));
            if(actionModule && ui.can("Delete"))cell.append(ui.deleteButton({url:"/admin-records/"+actionModule+"/"+row.id+"/delete",reload:()=>ui.reload(table),body:()=>original(row)}));
        }});
        const original=row=>{const data=new FormData();data.set("originalActive",row.active);return data;};
        if(actionModule) active.createdCell=(cell,_,row)=>{
            const label=row.active?"Deactivate":"Activate";
            cell.replaceChildren(ui.status(row.active,ui.can("Edit") ? button=>ui.perform(button,async()=>{
                await ui.request("/admin-records/"+actionModule+"/"+row.id+"/status",{method:"POST",body:original(row)});
                await ui.reload(table);ui.toast("Changes saved.");
            },{title:label+"?",message:label+' "'+(row[columns[0].data] || "this record")+'"?',label:"Yes, "+label.toLowerCase()+" it!"}) : null));
        };
        const table=ui.grid(tableId,url,columns,{serverSide:tableId==="#organization-grid",date});
        return table;
    }
    if(document.getElementById("organization-grid")) {
        const kind=document.getElementById("organization-grid").dataset.kind;
        const picker=document.getElementById("organization-kind");
        picker.onchange=()=>location.assign("/organization/"+picker.value);
        setup({tableId:"#organization-grid",url:params=>"/organization/"+kind+"/data?"+new URLSearchParams({
            draw:params.draw,start:params.start,length:params.length,search:params.search.value,date:params.date,
            sort:["name","code","description","active","createdUtc"][params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),
            columns:[{data:"name"},{data:"code"},{data:"description"},active,{data:"createdUtc",render:ui.when}],date:"createdUtc",pageUrl:"/organization/"+kind,actionModule:"organization"});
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
        columns:[{data:"name"},{data:"email"},status,{data:"createdUtc",render:ui.when}],date:"createdUtc"});
    if(document.getElementById("hr-request-table")) setup({
        tableId:"#hr-request-table",url:"/enterprise/requests",pageUrl:"/enterprise/hr",canEdit:row=>row.status==="Open",
        deleteModule:"hr-requests",canDelete:row=>row.status==="Open",
        columns:[{data:"category"},{data:"subject"},{data:"priority"},status,{data:"submittedUtc",render:ui.when}],date:"submittedUtc"});
    if(document.getElementById("leave-grid")) {
        const summary=document.getElementById("leave-balances");
        ui.request("/leave/balances").then(balances=>{
            summary.textContent=balances.map(balance=>balance.name+": "+balance.balance+" available").join(" · ");
        }).catch(error=>{summary.textContent=error.message;});
        const table=ui.grid("#leave-grid","/leave/applications",[{data:"leaveType"},{data:"startDate",render:ui.when},{data:"endDate",render:ui.when},{data:"requestedDays"},{data:"reason"},status,
            {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                if(row.status!=="Pending")return;
                link(cell,"Edit","/leave/"+row.id+"/edit");
                const button=ui.button("Cancel","close",()=>ui.perform(button,async()=>{
                    await ui.request("/leave/applications/"+row.id+"/cancel",{method:"POST"});
                    await ui.reload(table);ui.toast("Leave application cancelled.");
                },{title:"Cancel leave application?",message:"The application will be marked as cancelled and kept in your leave history.",label:"Yes, cancel it!"}),true);
                cell.append(button);
            }}],{date:"startDate"});
    }
    if(document.getElementById("attendance-request-grid")) {
        const table=ui.grid("#attendance-request-grid","/attendance/admin/requests",[{data:"employeeName"},{data:"type"},{data:"requestDate",render:ui.when},{data:"reason"},status,
                {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                    if(row.status!=="Pending")return;
                    if(ui.can("Edit"))link(cell,"Edit","/attendance/admin/management/"+row.id+"/edit");
                    if(ui.can("Approve"))for(const [label,decision,icon] of [["Approve","Approved","check"],["Reject","Rejected","close"]]){
                        const button=ui.button(label,icon,()=>ui.perform(button,async()=>{
                            const body=new FormData();body.set("decision",decision);
                            await ui.request("/attendance/admin/requests/"+row.id+"/decision",{method:"POST",body});
                            await ui.reload(table);ui.toast("Request "+decision.toLowerCase()+".");
                        },{title:label+" attendance request?",message:"This decision will be recorded against the selected request.",label:"Yes, "+label.toLowerCase()+" it!"}),decision==="Rejected");
                        cell.append(button);
                    }
                    if(ui.can("Delete"))cell.append(ui.deleteButton({url:"/admin-records/attendance-requests/"+row.id+"/delete",reload:()=>ui.reload(table)}));
                }}],{date:"requestDate"});
    }
    if(document.getElementById("work-table")) {
        const table=ui.grid("#work-table","/work/tasks",[
            {data:"title"},{data:"priority"},{data:"dueDate",render:ui.when},{data:"progress"},status,
            {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                if(ui.can("Edit"))link(cell,"Edit","/work/"+row.id+"/edit");
                if(ui.can("Delete") && row.status==="Pending")cell.append(ui.deleteButton({url:"/admin-records/tasks/"+row.id+"/delete",reload:()=>ui.reload(table)}));
            }}
        ],{date:"dueDate"});
    }
})();
