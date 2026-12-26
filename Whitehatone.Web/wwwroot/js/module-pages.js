(() => {
    "use strict";
    const ui = HrUI;
    const status = {data:"status",render:ui.statusText};
    function link(cell,label,url) {
        const a=document.createElement("a");a.className="ui-action";a.textContent=label;a.href=url;cell.append(a);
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
})();
