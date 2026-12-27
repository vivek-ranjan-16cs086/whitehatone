(() => {
    const node=document.getElementById("setup-grid"); if(!node)return;
    const kind=node.dataset.kind, offices=kind==="offices";
    const fields=offices?["name","address","city","state","radiusMeters","active"]:["name","start","clockInFrom","graceMinutes","halfDayMinutes","fullDayMinutes","multiplePunches"];
    const columns=fields.map(data=>({data}));
    if(offices)Object.assign(columns[5],{render:value=>value?"Active":"Inactive",createdCell:(cell,value)=>cell.replaceChildren(HrUI.status(value))});
    else {
        columns[2].render=(value,_,row)=>value?value.slice(0,5)+" – "+row.clockInUntil.slice(0,5):"Any time";
        columns[6].render=value=>value?"Multiple":"Single";
    }
    columns.push({data:null,orderable:false,searchable:false,render:()=>"",createdCell:(cell,_,row)=>{
        const link=document.createElement("a");link.href="/attendance/"+kind+"/"+row.id+"/edit";link.className="ui-action";link.textContent="Edit";
        if(HrUI.can("Edit"))cell.append(link);
        if(HrUI.can("Delete"))cell.append(HrUI.deleteButton({url:"/admin-records/"+kind+"/"+row.id+"/delete",reload:()=>HrUI.reload(table)}));
    }});
    const table=HrUI.grid(node,"/attendance/setup-data/"+kind,columns);
})();
