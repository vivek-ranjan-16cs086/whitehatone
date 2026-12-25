(() => {
    "use strict";
    const ui = HrUI;
    const active = {data:"active",render:value => value ? '<span class="ui-badge">Active</span>' : '<span class="ui-badge ui-badge-pending">Inactive</span>'};
    function valueForm(form,row) {
        form.reset();
        for (const element of form.elements) {
            if(!element.name || element.name.startsWith("__")) continue;
            const key=element.name[0].toLowerCase()+element.name.slice(1);
            if(row[key]===undefined)continue;
            if(element.type==="checkbox")element.checked=!!row[key];
            else element.value=row[key] ?? "";
        }
        ui.showError(form,"");
    }
    function editColumn(form,modal) {
        return {data:null,orderable:false,searchable:false,defaultContent:"",render:()=>"",
            createdCell:(cell,_,row)=>{
                cell.append(ui.button("Edit","edit",()=>{
                    valueForm(form,row);
                    bootstrap.Modal.getOrCreateInstance(modal).show();
                }));
            }};
    }
    function setup({tableId,url,columns,formId,modalId,saveUrl,edit=false,options={}}) {
        const form=document.getElementById(formId), modal=document.getElementById(modalId);
        if(edit) {
            const header=document.querySelector(tableId+" thead tr");
            if(header.children.length===columns.length){
                const th=document.createElement("th");th.textContent="Actions";header.append(th);
            }
            columns.push(editColumn(form,modal));
        }
        const table=ui.grid(tableId,url,columns,options);
        if(form) {
            ui.bindForm(form,{url:saveUrl || url,saved:()=>ui.reload(table)});
            document.querySelectorAll('[data-bs-target="#'+modalId+'"]').forEach(button=>{
                button.addEventListener("click",()=>{form.reset();ui.showError(form,"");if(form.elements.namedItem("Id"))form.elements.namedItem("Id").value="";});
            });
        }
        return table;
    }
    if(document.getElementById("organization-grid")) {
        const kind=document.getElementById("organization-grid").dataset.kind;
        const form=document.getElementById("organization-form");
        setup({tableId:"#organization-grid",url:params=>"/organization/"+kind+"/data?"+new URLSearchParams({
            draw:params.draw,start:params.start,length:params.length,search:params.search.value,
            sort:["name","code","description","active"][params.order[0]?.column] || "name",descending:params.order[0]?.dir==="desc"}),
            columns:[{data:"name"},{data:"code"},{data:"description"},active],formId:form.id,modalId:"organization-modal",edit:true,
            saveUrl:()=>"/organization/"+kind+(form.elements.Id.value?"/"+form.elements.Id.value:""),
            options:{serverSide:true}});
    }
    if(document.getElementById("leave-type-grid")) setup({
        tableId:"#leave-type-grid",url:"/leave/types/data",saveUrl:"/leave/types",formId:"leave-type-form",modalId:"leave-type-modal",edit:true,
        columns:[{data:"name"},{data:"code"},{data:"company"},{data:"paid",render:value=>value?"Yes":"No"},active]});
    if(document.getElementById("payroll-components")) setup({
        tableId:"#payroll-components",url:"/payroll/components",formId:"component-form",modalId:"component-modal",edit:true,
        columns:[{data:"name"},{data:"code"},{data:"kind"},{data:"calculation"},active]});
    if(document.getElementById("performance-kpis")) setup({
        tableId:"#performance-kpis",url:"/performance/kpis",formId:"kpi-form",modalId:"kpi-modal",
        columns:[{data:"title"},{data:"department"},{data:"unit"},{data:"target"},{data:"weightage"},{data:"frequency"}]});
    if(document.getElementById("candidate-grid")) {
        const table=setup({tableId:"#candidate-grid",url:"/enterprise/candidates",formId:"candidate-form",modalId:"candidate-modal",
            columns:[{data:"name"},{data:"email"},{data:"status"},{data:"createdUtc"}]});
        table.on("xhr",(_,settings,result)=>{
            const region=document.getElementById("recruitment-funnel");region.replaceChildren();
            for(const status of ["ApplicationReceived","Screening","Interview","Selection","Offer","Joined","Rejected"]) {
                const card=document.createElement("div"),label=document.createElement("strong"),count=document.createElement("div");
                card.className="col-md-2";label.textContent=status.replace(/([a-z])([A-Z])/g,"$1 $2");
                count.textContent=result.data.filter(row=>row.status===status).length;card.append(label,count);region.append(card);
            }
        });
    }
    if(document.getElementById("hr-request-grid")) setup({
        tableId:"#hr-request-table",url:"/enterprise/requests",formId:"hr-request-form",modalId:"request-modal",
        columns:[{data:"category"},{data:"subject"},{data:"priority"},{data:"status"}]});
    if(document.getElementById("leave-form")) {
        const form=document.getElementById("leave-form");
        async function load() {
            const balances=await ui.request("/leave/balances");
            const region=document.getElementById("leave-balances"),select=document.getElementById("leave-type");region.replaceChildren();select.replaceChildren();
            for(const balance of balances) {
                const card=document.createElement("div"),name=document.createElement("strong"),value=document.createElement("div");
                card.className="col-md-3";name.textContent=balance.name;value.textContent=balance.balance+" available";
                card.append(name,value);region.append(card);select.add(new Option(balance.name,balance.id));
            }
        }
        load().catch(error=>ui.toast(error.message,true));
        ui.bindForm(form,{url:"/leave/applications",saved:load,updating:()=>false});
    }
    if(document.getElementById("attendance-request-grid")) {
        const table=setup({
            tableId:"#attendance-request-grid",url:"/attendance/admin/requests",formId:"attendance-request-form",modalId:"request-modal",
            columns:[{data:"employeeName"},{data:"type"},{data:"requestDate"},{data:"reason"},{data:"status"},
                {data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
                    if(row.status!=="Pending")return;
                    for(const [label,decision,icon] of [["Approve","Approved","check"],["Reject","Rejected","close"]]){
                        const button=ui.button(label,icon,()=>ui.perform(button,async()=>{
                            const body=new FormData();body.set("decision",decision);
                            await ui.request("/attendance/admin/requests/"+row.id+"/decision",{method:"POST",body});
                            await ui.reload(table);ui.toast("Request "+decision.toLowerCase()+".");
                        },{title:label+" attendance request?",message:"This decision will be recorded against the selected request.",label,danger:decision==="Rejected"}),decision==="Rejected");
                        cell.append(button);
                    }
                }}]});
        ui.request("/attendance/admin/statuses").then(rows=>{
            const list=document.getElementById("attendance-status-list");list.replaceChildren();
            for(const row of rows){const item=document.createElement("p");item.textContent=row.name+" · "+(row.active?"Active":"Inactive");list.append(item);}
        }).catch(error=>ui.toast(error.message,true));
    }
    if(document.getElementById("work-table")) {
        const table=ui.grid("#work-table",params=>"/work/tasks?"+new URLSearchParams({start:params.start,length:params.length,search:params.search.value}),
            [{data:"title"},{data:"priority"},{data:"dueDate"},{data:"progress"},{data:"status"}]);
        table.on("xhr",(_,settings,result)=>{
            const rows=result.data || [],board=document.getElementById("work-kanban"),calendar=document.getElementById("work-calendar");
            board.replaceChildren();calendar.replaceChildren();
            for(const status of ["Pending","InProgress","OnHold","UnderReview","Completed","Rejected","Cancelled"]){
                const group=document.createElement("div"),heading=document.createElement("h3");
                group.className="col-md-3";heading.textContent=status.replace(/([a-z])([A-Z])/g,"$1 $2");group.append(heading);
                const items=rows.filter(row=>row.status===status);
                for(const row of items){const card=document.createElement("p");card.textContent=row.title;group.append(card);}
                if(!items.length)group.append(document.createTextNode("No tasks."));
                board.append(group);
            }
            for(const row of rows.filter(row=>row.dueDate).sort((a,b)=>a.dueDate.localeCompare(b.dueDate))){
                const item=document.createElement("p");item.textContent=row.dueDate+" — "+row.title;calendar.append(item);
            }
            if(!calendar.childElementCount)calendar.textContent="No scheduled tasks.";
        });
        document.querySelectorAll("[data-view]").forEach(button=>button.addEventListener("click",()=>{
            document.querySelectorAll("[data-view]").forEach(item=>item.classList.toggle("active",item===button));
            for(const view of ["list","kanban","calendar"])document.getElementById("work-"+view).classList.toggle("d-none",button.dataset.view!==view);
            table.columns.adjust();
        }));
    }
})();

