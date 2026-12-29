(() => {
    "use strict";
    const root = document.querySelector("#access-manager");
    const cfg = JSON.parse(root.dataset.config);
    const base = "/access/" + cfg.page;
    const get = id => document.getElementById(id);
    const form = get("access-form");
    const editingPage = cfg.mode === "form";
    // Opened from the page of an employee: the employee is known, and saving returns there.
    const employee = editingPage && cfg.fields.includes("EmployeeId") ? Number(new URLSearchParams(location.search).get("employee")) || null : null;
    const back = employee ? "/attendance/employees/"+employee+"/view" : base;
    if(employee) {const link=form.querySelector("a.btn-secondary");link.href=back;link.textContent="Back to employee";}
    const text = DataTable.render.text();
    const csrf = root.querySelector("[name=__RequestVerificationToken]").value;
    let actions = {}, current = {}, busy = false;
    const toast = HrUI.toast, request = HrUI.request;
    const names = cfg.columns.map(key=>key[0].toLowerCase()+key.slice(1));
    const output = format => base+"/output/"+format+"?"+new URLSearchParams({
        columns:names.filter((_,index)=>grid.column(index+1).visible()).join(","),search:grid.search(),date:HrUI.listDate()});
    // Export and Print stay on the server, which checks the separate Export and Print permissions.
    const exported = async() => HrExport.parseCsv(await request(output("csv")));
    const download = format => async() => {const link=document.createElement("a");link.href=output(format);link.download="";link.click();};
    const grid = editingPage ? null : HrUI.grid("#access-grid",null,
        [...names.map(data=>data==="active" ? {data,render:value=>value?"Active":"Inactive",createdCell:(cell,_,row)=>
            cell.replaceChildren(HrUI.status(row.active,actions.Edit?.includes(row.id) ? ()=>change(row,"status").catch(e=>toast(e.message,true)) : null))} :
            data==="effectiveDate" ? {data,render:(value,type)=>HrUI.when(value?.slice(0,10),type)} : data==="createdAt" ? {data,render:HrUI.when} : {data}),
            {data:null,orderable:false,searchable:false,createdCell:(cell,_,row)=>{
                cell.replaceChildren();
                const add=(label,icon,run)=>{
                    const element=HrUI.button(label,icon,()=>run().catch(e=>toast(e.message,true)));
                    if(label==="Delete")element.classList.add("ui-action-delete");
                    cell.append(element);
                };
                function link(label, suffix) {
                    const a=document.createElement("a"); a.className="ui-action"; a.textContent=label;
                    a.href=base+"/"+row.id+suffix;cell.append(a);
                }
                if(!actions.Edit?.includes(row.id) || cfg.page==="workforce") link("View","/view");
                if(cfg.page==="documents")add("Download","download",async()=>{location.href=base+"/file/"+row.id;});
                if(actions.Edit?.includes(row.id)) {
                    link("Edit","/edit");
                }
                if(actions.Delete?.includes(row.id)) add("Delete","trash",()=>change(row,"archive"));
            },defaultContent:"",render:()=>""}],{
        serverSide:true,date:names.includes("createdAt") && "createdAt",
        ajax:async (params,done) => {
            const order = params.order[0];
            const query = new URLSearchParams({draw:params.draw,start:params.start,length:params.length,
                search:params.search.value,sort:names[order?.column] || "name",descending:order?.dir === "desc",date:params.date});
            try { const result = await request(base+"/list?"+query); actions = result.actions; done(result); }
            catch(e) { toast(e.message,true); done({draw:params.draw,recordsTotal:0,recordsFiltered:0,data:[]}); }
        },
        tools:{exports:{
            Copy:cfg.canExport && (async()=>{await HrExport.copy(await exported());toast("Table copied.");}),
            Excel:cfg.canExport && download("xlsx"),
            PDF:cfg.canExport && (async()=>HrExport.pdf(await exported(),document.querySelector("main h1").textContent)),
            Print:cfg.canPrint && (async()=>{
                const frame=document.createElement("iframe");frame.hidden=true;
                frame.onload=()=>{frame.contentWindow.onafterprint=()=>frame.remove();frame.contentWindow.print();};
                frame.src=output("print");root.append(frame);
            }),
            CSV:cfg.canExport && download("csv")
        }}
    });
    const lower = key => key[0].toLowerCase()+key.slice(1);
    const labels = {RoleId:"Assigned role",EmployeeId:"Employee",PermissionId:"Permission",ResponsibilityId:"Responsibility",
        ManagerId:"Reporting manager",Kpi:"KPI mapping",Outcome:"Expected outcome",EffectiveDate:"Effective date"};
    const references = {RoleId:"roles",ResponsibilityId:"responsibilities",PermissionId:"permissions",ManagerId:"employees",EmployeeId:"employees",
        OfficeId:"offices",ShiftId:"shifts",Department:"departments",Designation:"designations"};
    if(cfg.page==="workforce"){references.Category="employment-types";labels.Category="Employment type";labels.EffectiveDate="Joining date";}
    const suggestions = ["offices","shifts","departments","designations","employment-types"];
    if(cfg.page==="roles") labels.Code="Slug";
    if(cfg.page==="modules") {labels.Name="Module name";labels.Category="Group";labels.Description="Short description";}
    if(cfg.page==="transfers") labels.OfficeId="Company";
    if(cfg.page==="contacts"){labels.Description="Phone";labels.Category="Relationship";}
    if(cfg.page==="departments") labels.Name="Department name";
    if(cfg.page==="company-policies") {labels.Name="Policy title";labels.Category="Type";labels.EffectiveDate="Effective from";labels.Description="Policy text";}
    const slugOf=name=>name.toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-+/,"").slice(0,64).replace(/-+$/,"");
    // One searchable dropdown. The original field stays in the form, hidden, and keeps the value that is saved.
    // Ids can only be chosen from the list; names such as a department may also be typed.
    async function combo(input,label,key,readOnly) {
        const target=references[key], byId=key.endsWith("Id");
        const rows=async query=>{
            const url=target==="employees"?"/access/employees?":suggestions.includes(target)?"/access/choices/"+target+"?":"/access/"+target+"/list?length=100&";
            const result=await request(url+new URLSearchParams(query));
            return (result.data || result).filter(r=>r.active!==false && !(r.isSystem && r.code==="SUPERADMIN"));
        };
        const text=document.createElement("input"), box=document.createElement("div"), list=document.createElement("div");
        const title=label.textContent.trim();
        text.type="text";text.className="form-control ui-combo-input";text.autocomplete="off";text.placeholder="Select "+title.toLowerCase();text.disabled=readOnly;
        text.setAttribute("aria-label",title);text.setAttribute("role","combobox");text.setAttribute("aria-expanded","false");text.setAttribute("aria-autocomplete","list");
        list.className="ui-combo-list";list.id="access-options-"+key;list.hidden=true;list.setAttribute("role","listbox");text.setAttribute("aria-controls",list.id);
        box.className="ui-combo";
        let chosen=input.value;
        try {
            if(!byId || !input.value) {if(!readOnly) await rows({search:""});}
            else if(target==="employees" || suggestions.includes(target)) chosen=(await rows({id:input.value}))[0]?.name || "No. "+input.value;
            else chosen=(await request("/access/"+target+"/record/"+input.value)).name;
        }
        // Without permission for the list, the plain field remains.
        catch {return;}
        text.value=chosen;input.hidden=true;box.append(text,list);label.append(box);
        let options=[],active=-1,turn=0,timer;
        const mark=index=>{
            active=index;
            [...list.querySelectorAll("[role=option]")].forEach((node,n)=>{node.setAttribute("aria-selected",n===index);if(n===index){text.setAttribute("aria-activedescendant",node.id);node.scrollIntoView({block:"nearest"});}});
            if(index<0)text.removeAttribute("aria-activedescendant");
        };
        const close=()=>{turn++;clearTimeout(timer);list.hidden=true;text.setAttribute("aria-expanded","false");mark(-1);};
        const pick=row=>{chosen=text.value=row.name;input.value=byId?row.id:row.name;close();};
        async function show(search) {
            const mine=++turn;
            let found;
            try {found=await rows({search});} catch(e) {if(mine===turn)toast(e.message,true);return;}
            if(mine!==turn)return;
            options=found;
            list.replaceChildren(...found.map((row,index)=>{
                const node=document.createElement("div");node.id=list.id+"-"+index;node.setAttribute("role","option");node.textContent=row.name;
                if(row.detail){const small=document.createElement("small");small.textContent=row.detail;node.append(small);}
                node.onclick=()=>pick(row);
                return node;
            }));
            if(!found.length){const none=document.createElement("p");none.textContent=byId || !search?"No matches.":"Not in the list yet. It is saved as typed.";list.append(none);}
            list.hidden=false;text.setAttribute("aria-expanded","true");mark(-1);
        }
        // Keeps the cursor in the field, and the label from opening the list again.
        list.onmousedown=event=>event.preventDefault();
        list.addEventListener("click",event=>event.preventDefault());
        text.onclick=()=>{if(list.hidden){text.select();show("");}};
        text.oninput=()=>{
            if(!byId)input.value=chosen=text.value.trim();
            clearTimeout(timer);turn++;timer=setTimeout(()=>show(text.value.trim()),200);
        };
        text.onkeydown=event=>{
            if(event.key==="ArrowDown" || event.key==="ArrowUp"){
                event.preventDefault();
                if(list.hidden)show("");
                else if(options.length)mark((active+(event.key==="ArrowDown"?1:active<0?0:-1)+options.length)%options.length);
            } else if(event.key==="Enter"){
                event.preventDefault();
                const row=options[active] || (byId && !list.hidden && text.value.trim()?options[0]:null);
                if(row && !list.hidden)pick(row); else close();
            } else if(event.key==="Escape" && !list.hidden){event.preventDefault();close();}
        };
        text.onblur=()=>{
            close();
            if(!byId)return;
            // Text that was not chosen from the list goes back to the last choice; an empty field clears it.
            if(!text.value.trim())input.value=chosen="";
            text.value=chosen;
        };
    }
    async function open(id,readOnly) {
        current = id ? await request(base+"/record/"+id) : {company:cfg.companies && !cfg.companies.includes("WhitehatOne") ? cfg.companies[0] : "WhitehatOne",priority:0,active:true,employeeId:employee};
        const wrapper=get("access-fields"); wrapper.replaceChildren();
        form.querySelector("[role=alert]").textContent="";

        if(cfg.page==="workforce" && readOnly) {

            await showProfile(id,wrapper);
            form.querySelector("[type=submit]").hidden=true;return;
        }
        const fields = readOnly ? [...cfg.fields.filter(key=>key!=="Active"),"Active","CreatedBy","CreatedAt","UpdatedBy","UpdatedAt","Revision"] : cfg.fields;
        for (const key of fields) {
            const value=current[lower(key)];
            const own=readOnly?null:{Category:cfg.groups}[key];
            const choices=own || {Company:readOnly || !cfg.companies ? null : [...new Set([...cfg.companies,...(id ? [value] : [])])],Frequency:cfg.frequencies,Module:Object.keys(cfg.modules),Action:cfg.page==="authorities"?["Approve","Reject"]:cfg.actions,Scope:cfg.scopes}[key];
            const label=document.createElement("label"); label.className="d-block mb-2";
            label.textContent=labels[key] || key.replace(/([a-z])([A-Z])/g,"$1 $2");
            const input=document.createElement(choices?"select":key==="Description" && cfg.page!=="contacts"?"textarea":"input"); input.name=key; input.disabled=readOnly;
            input.className=choices?"form-select":"form-control";
            if(choices) for(const c of choices) input.add(new Option(key==="Module"?cfg.modules[c]:c,c));
            if(key.endsWith("Id") || key==="Priority") {input.type="number";input.min=key==="Priority"?0:1;}
            else if(key==="EffectiveDate") input.type="date";
            else if(key==="FileContent") {input.type="file";input.accept="image/png,image/jpeg";}
            if(key==="Active") {
                input.type="checkbox";input.className="";input.checked=value!==false;
                label.className="form-check";label.prepend(input);wrapper.append(label);continue;
            }
            if(value!=null) input.value=key==="EffectiveDate"?value.slice(0,10):value;
            label.append(input); wrapper.append(label);
            if(cfg.page==="modules") input.required=key==="Name";
            if(cfg.companies) input.required=["Name","Code"].includes(key) || cfg.page==="company-policies" && key==="Description";
            // The company is chosen once; only a record of a former company can still be moved.
            if(id && !readOnly && key==="Company" && cfg.companies?.includes(value)) input.disabled=true;
            if(own) {
                if(!value) {const none=new Option("Select "+(labels[key] || key).toLowerCase(),"",true,true);none.disabled=true;input.prepend(none);input.required=true;}
                else if(!own.includes(value)) {input.add(new Option(value,value));input.value=value;}
                input.add(new Option("+ Add new…",""));
                input.onchange=()=>{
                    if(input.selectedIndex!==input.options.length-1)return;
                    const typed=document.createElement("input");typed.name=key;typed.className="form-control";typed.maxLength=100;typed.required=true;
                    typed.placeholder="New "+(labels[key] || key).toLowerCase();input.replaceWith(typed);typed.focus();
                };
            }
            if(employee && key==="EmployeeId") {label.hidden=true;label.className="";continue;}
            if(references[key]) await combo(input,label,key,readOnly);
        }
        for(const area of wrapper.querySelectorAll("textarea")) {area.rows=3;area.maxLength=500;}
        if(cfg.page==="roles" && !readOnly) {
            // The slug follows the name until somebody types a slug of their own.
            const {Name:name,Code:slug}=Object.fromEntries(["Name","Code"].map(key=>[key,form.elements.namedItem(key)]));
            let own=false;name.required=slug.required=true;name.maxLength=120;slug.maxLength=64;
            name.addEventListener("input",()=>{if(!own)slug.value=slugOf(name.value);});
            slug.addEventListener("input",()=>{own=slug.value!=="";});
            slug.addEventListener("change",()=>{slug.value=slugOf(slug.value || name.value);});
        }
        form.querySelector("[type=submit]").hidden=readOnly;
        form.querySelector("[type=submit]").disabled=readOnly;
    }
    async function post(row,operation,body) {
        return request(base+"/"+operation+"/"+(row.id||0),{method:"POST",headers:{"Content-Type":"application/json",RequestVerificationToken:csrf},
            body:JSON.stringify({...body,revision:row.revision || 0})});
    }
    async function refreshNavigation() {
        const {pages,groups}=await request("/access/navigation");
        const rail=document.querySelector("#rail nav");
        const expanded=new Set([...rail.querySelectorAll("details[open]")].map(node=>node.dataset.navGroup));
        rail.replaceChildren();
        const here=item=>location.pathname===item.url || location.pathname.startsWith(item.url+"/") || !!item.tabs?.some(here);
        for(const group of groups) {
            if(group.direct) {
                const link=document.createElement("a"),text=document.createElement("span");
                link.className="nav-direct"+(group.links.some(here)?" selected":"");link.href=group.links[0].url;link.title=group.title;
                text.className="nav-link-label";text.textContent=group.label;link.append(HrUI.icon(group.icon),text);rail.append(link);
                continue;
            }
            const nav=document.createElement("details"),heading=document.createElement("summary"),label=document.createElement("span");
            nav.dataset.navGroup=group.title;nav.setAttribute("name","navigation");nav.open=expanded.has(group.title);
            label.className="nav-group-label";label.textContent=group.label;heading.append(HrUI.icon(group.icon),label);nav.append(heading);
            for(const item of group.links) {
                const link=document.createElement("a"),text=document.createElement("span");link.href=item.url;link.title=item.title;
                text.className="nav-link-label";text.textContent=item.label;link.append(HrUI.icon(item.icon),text);
                if(here(item)){link.className="selected";link.setAttribute("aria-current","page");nav.open=true;}
                nav.append(link);
            }
            rail.append(nav);
        }
        if(!pages.includes(cfg.page)) root.hidden=true;
    }
    function refreshed() {
        HrUI.reload(grid);
        refreshNavigation().catch(e=>toast(e.message));
    }
    const CompanyText={companies:"It can no longer be chosen for new records. Its employees keep their access.",departments:"It is no longer suggested for employees.","company-policies":"It is marked as no longer in force."};
    const turnedOff=(name,again)=>'Roles lose their access to "'+name+'" until you '+again+" it again. Super Admin and HR keep theirs.";
    async function change(row,op) {
        if(busy) return;
        busy=true;
        try {
            const label=op==="archive"?"Delete":row.active?"Deactivate":"Activate";
            if(!await HrUI.confirm(cfg.page==="modules" && (op==="archive" || op==="status" && row.active)?{title:label+"?",
                message:turnedOff(row.name,op==="archive"?"add":"activate"),label:"Yes, "+label.toLowerCase()+" it!"}:op==="archive"?HrUI.removal:{title:label+"?",message:label+' "'+row.name+'"?',label:"Yes, "+label.toLowerCase()+" it!"})) return;
            await post(row,op,{active:!row.active});refreshed();toast("Changes saved.");
        } finally {busy=false;}
    }
    if(form) form.onsubmit=async event=>{
        event.preventDefault(); if(busy)return;
        const submit=form.querySelector("[type=submit]");submit.disabled=busy=true;
        try {

            const body={};
            for(const key of cfg.fields) {
                const input=form.elements.namedItem(key);
                if(input.type==="file"){
                    const file=input.files[0];if(!file)continue;
                    if(file.size>2097152)throw Error("Choose a scan up to 2 MB.");
                    body.fileContent=await new Promise((resolve,reject)=>{const reader=new FileReader();reader.onload=()=>resolve(reader.result.split(",")[1]);reader.onerror=reject;reader.readAsDataURL(file);});continue;
                }
                body[lower(key)]=input.type==="checkbox"?input.checked:input.type==="number"?(input.value===""?null:Number(input.value)):(input.value||null);
            }
            if(cfg.fields.includes("Active")) {
                if(current.id && current.active && !body.active && !await HrUI.confirm({title:"Deactivate?",label:"Yes, deactivate it!",
                    message:cfg.page==="modules"?turnedOff(current.name,"activate"):CompanyText[cfg.page] || "Employees with this role lose the access it gives until you activate it again."})) return;
            }
            await post(current,"save",body);location.assign(back);
        } catch(e){form.querySelector("[role=alert]").textContent=e.message;}
        finally{submit.disabled=busy=false;}
    };
    if(editingPage) open(cfg.id, cfg.readOnly).catch(e=>{
        form.querySelector("[role=alert]").textContent=e.message;
        form.querySelector("[type=submit]").disabled=true;
    });
    async function showProfile(id,wrapper){
        const tabs=document.createElement("div"),section=document.createElement("section");
        tabs.className="nav nav-pills gap-1 mb-3";wrapper.append(tabs,section);
        let selected;
        function display(value){
            if(value==null || value==="")return document.createTextNode("—");
            if(typeof value!=="object")return document.createTextNode(String(value));
            if(Array.isArray(value)){
                if(!value.length)return document.createTextNode("No records.");
                const list=document.createElement("ul");for(const item of value){const li=document.createElement("li");li.append(display(item));list.append(li);}return list;
            }
            const dl=document.createElement("dl");
            for(const [key,item] of Object.entries(value)){const dt=document.createElement("dt"),dd=document.createElement("dd");
                dt.textContent=key.replace(/([a-z])([A-Z])/g,"$1 $2");dd.append(display(item));dl.append(dt,dd);}
            return dl;
        }
        for(const title of ["Overview","Employment","Attendance","Documents","Responsibilities","Assets","Activity History"]){
            const tab=document.createElement("button");tab.type="button";tab.className="btn btn-outline-secondary btn-sm";tab.textContent=title;tabs.append(tab);
            tab.onclick=async()=>{
                selected=title;for(const b of tabs.children)b.classList.toggle("active",b===tab);section.textContent="Loading…";
                try{
                    const data=await request(base+"/profile/"+id+"/"+title.toLowerCase().replace(" ","-"));
                    if(selected!==title)return;
                    const {canEditPersonal,revision,...overview}=data;
                    section.replaceChildren(display(title==="Overview"?overview:data));
                    if(title==="Overview" && canEditPersonal){
                        const edit=document.createElement("button");edit.type="button";edit.className="btn btn-secondary";edit.textContent="Edit personal information";section.append(edit);
                        edit.onclick=()=>{
                            section.replaceChildren();
                            const inputs={};
                            for(const key of ["mobile","address","birthDate"]){
                                const label=document.createElement("label"),input=document.createElement("input");
                                label.textContent=key==="birthDate"?"Birth date":key;label.className="d-block";input.className="form-control";
                                input.type=key==="birthDate"?"date":"text";input.value=overview.personal?.[key]??"";label.append(input);section.append(label);inputs[key]=input;
                            }
                            const save=document.createElement("button");save.type="button";save.className="btn btn-primary";save.textContent="Save personal information";section.append(save);
                            save.onclick=async()=>{save.disabled=true;try{
                                if(!await HrUI.confirm())return;
                                const payload={revision};for(const [key,input] of Object.entries(inputs))payload[key]=input.value||null;
                                await request(base+"/profile/"+id+"/personal",{method:"POST",headers:{"Content-Type":"application/json",RequestVerificationToken:csrf},body:JSON.stringify(payload)});
                                toast("Personal information saved.");await tab.onclick();if(grid) HrUI.reload(grid);
                            }catch(e){form.querySelector("[role=alert]").textContent=e.message;}finally{save.disabled=false;}};
                        };
                    }
                }
                catch(e){if(selected===title)section.textContent=e.message;}
            };
        }
        await tabs.firstChild.onclick();
    }
    get("staff-import")?.addEventListener("change",async event=>{
        const input=event.target,file=input.files[0];if(!file)return;input.disabled=true;
        const result=get("staff-import-result");
        try{
            if(file.size>500000)throw Error("Select a CSV under 500 KB.");
            const reply=await request(base+"/import",{method:"POST",headers:{"Content-Type":"application/json",RequestVerificationToken:csrf},body:JSON.stringify({csv:await file.text()})});
            result.textContent=[reply.inserted+" employee(s) created.",...reply.errors.map(e=>"Row "+e.row+": "+e.message)].join("\n");HrUI.reload(grid);
        }catch(e){result.textContent=e.message;}finally{input.value="";input.disabled=false;}
    });
    document.addEventListener("access-changed",refreshed);
})();
