(() => {
    "use strict";
    const form=document.querySelector("[data-admin-form]");
    if(!form)return;
    const record=JSON.parse(form.dataset.record || "null");
    if(record) for(const input of form.elements){
        if(!input.name || input.name.startsWith("__"))continue;
        const key=input.name[0].toLowerCase()+input.name.slice(1);
        if(record[key]===undefined)continue;
        if(input.type==="checkbox")input.checked=!!record[key];
        else input.value=record[key] ?? "";
    }
    form.addEventListener("submit",event=>{
        event.preventDefault();
        if(!form.reportValidity())return;
        const active=form.elements.namedItem("Active");
        const changed=record && active && active.checked!==record.active;
        const label=active?.checked ? "Activate" : "Deactivate";
        HrUI.perform(form,async()=>{
            await HrUI.request(form.dataset.saveUrl,{method:"POST",body:HrUI.formData(form)});
            location.assign(form.dataset.listUrl);
        },changed?{title:label+" record?",message:"Save these changes and update the record's status?",label,danger:!active.checked}:null);
    });
})();
