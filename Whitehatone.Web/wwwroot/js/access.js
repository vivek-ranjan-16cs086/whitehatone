(() => {
    "use strict";
    const root = document.querySelector("#access-manager");
    const cfg = JSON.parse(root.dataset.config);
    const base = "/access/" + cfg.page;
    const get = id => document.getElementById(id);
    const form = get("access-form");
    const editingPage = cfg.mode === "form";
    const text = DataTable.render.text();
    const csrf = root.querySelector("[name=__RequestVerificationToken]").value;
    let actions = {}, current = {}, busy = false;
    const toast = HrUI.toast, request = HrUI.request;
    const names = cfg.columns.map(key=>key[0].toLowerCase()+key.slice(1));
    const archived = () => get("access-archived").checked;
    const output = format => base+"/output/"+format+"?"+new URLSearchParams({
        columns:names.filter((_,index)=>grid.column(index).visible()).join(","),search:grid.search(),archived:archived()});
    // Export and Print stay on the server, which checks the separate Export and Print permissions.
    const exported = async() => HrExport.parseCsv(await request(output("csv")));
    const download = format => async() => {const link=document.createElement("a");link.href=output(format);link.download="";link.click();};
    const grid = editingPage ? null : HrUI.grid("#access-grid",null,
        [...names.map(data=>data==="active" ? {data,render:value=>value?'<span class="ui-badge">Active</span>':'<span class="ui-badge ui-badge-pending">Inactive</span>'} : {data}),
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
                if(cfg.page==="documents" && !row.archived)add("Download","download",async()=>{location.href=base+"/file/"+row.id;});
                if (row.archived) {
                    if(actions.Restore?.includes(row.id)) add("Restore","restore",()=>change(row,"restore"));
                    return;
                }
                if(actions.Edit?.includes(row.id)) {
                    link("Edit","/edit");
                    add(row.active?"Deactivate":"Activate","power",()=>change(row,"status"));
                }
                if(actions.Delete?.includes(row.id)) add("Delete","trash",()=>change(row,"archive"));
            },defaultContent:"",render:()=>""}],{
        serverSide:true,
        ajax:async (params,done) => {
            const order = params.order[0];
            const query = new URLSearchParams({draw:params.draw,start:params.start,length:params.length,
                search:params.search.value,sort:names[order?.column] || "name",descending:order?.dir === "desc",archived:archived()});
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
    if(grid) get("access-archived").onchange=()=>grid.ajax.reload();
    const lower = key => key[0].toLowerCase()+key.slice(1);
    const labels = {RoleId:"Assigned role",EmployeeId:"Employee",PermissionId:"Permission",ResponsibilityId:"Responsibility",
        ManagerId:"Reporting manager",IsSystem:"Protected system role",Kpi:"KPI mapping",Outcome:"Expected outcome",EffectiveDate:"Effective date"};
    const references = {RoleId:"roles",ResponsibilityId:"responsibilities",PermissionId:"permissions",ManagerId:"employees",EmployeeId:"employees",
        OfficeId:"locations",BranchId:"branches",TeamId:"teams",GradeId:"grades",Department:"departments",Designation:"designations"};
    if(cfg.page==="workforce"){references.Category="employment-types";labels.Category="Employment type";labels.EffectiveDate="Joining date";}
    if(cfg.page==="companies") labels.Code="Employee code prefix";
    if(cfg.page==="contacts"){labels.Description="Phone";labels.Category="Relationship";}
    if(cfg.page==="salary-records") {labels.Amount="Amount (INR)";labels.Category="Pay component";}
    async function open(id,readOnly) {
        current = id ? await request(base+"/record/"+id) : {company:"WhitehatOne",priority:0};
        const wrapper=get("access-fields"); wrapper.replaceChildren();
        form.querySelector("[role=alert]").textContent="";

        if(cfg.page==="workforce" && readOnly) {

            await showProfile(id,wrapper);
            form.querySelector("[type=submit]").hidden=true;return;
        }
        const fields = readOnly ? [...cfg.fields,"Active","CreatedBy","CreatedAt","UpdatedBy","UpdatedAt","Revision"] : cfg.fields;
        for (const key of fields) {
            const value=current[lower(key)];
            const choices={Frequency:cfg.frequencies,Module:Object.keys(cfg.modules),Action:cfg.page==="authorities"?["Approve","Reject"]:cfg.actions,Scope:cfg.scopes}[key];
            const label=document.createElement("label"); label.className="d-block mb-2";
            label.textContent=labels[key] || key.replace(/([a-z])([A-Z])/g,"$1 $2");
            const input=document.createElement(choices?"select":"input"); input.name=key; input.disabled=readOnly;
            input.className=choices?"form-select":"form-control";
            if(choices) for(const c of choices) input.add(new Option(key==="Module"?cfg.modules[c]:c,c));
            if(key==="IsSystem") {input.type="checkbox"; input.className="form-check-input ms-2";input.checked=!!value;}
            else if(key.endsWith("Id") || key==="Priority") {input.type="number";input.min=key==="Priority"?0:1;}
            else if(key==="EffectiveDate") input.type="date";
            else if(key==="FileContent") {input.type="file";input.accept="image/png,image/jpeg";}
            else if(["Latitude","Longitude","RadiusMeters","Amount"].includes(key)){input.type="number";input.step="any";}
            if(key!=="IsSystem" && value!=null) input.value=key==="EffectiveDate"?value.slice(0,10):value;
            label.append(input); wrapper.append(label);
            if(references[key] && !readOnly) {
                const list=document.createElement("datalist"); list.id="access-options-"+key; wrapper.append(list);input.setAttribute("list",list.id);
                const filter=document.createElement("input"); filter.type="search";filter.placeholder="Find by name";filter.className="form-control form-control-sm";
                label.insertBefore(filter,input);
                const load=async()=>{
                    const target=references[key], q=encodeURIComponent(filter.value);
                    const result=await request(target==="employees"?"/access/employees?search="+q:"/access/"+target+"/list?length=100&search="+q);
                    list.replaceChildren(...(result.data || result).filter(r=>r.active!==false && !(r.isSystem && r.code==="SUPERADMIN")).map(r=>new Option(r.name,key==="OfficeId"?r.officeId:key.endsWith("Id")?r.id:r.name)));
                };
                filter.onchange=()=>load().catch(e=>toast(e.message));
                load().catch(()=>{filter.hidden=true;});
            }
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
        for(const group of groups) {
            const nav=document.createElement("details"),heading=document.createElement("summary"),label=document.createElement("span");
            nav.dataset.navGroup=group.title;nav.open=expanded.has(group.title);
            label.className="nav-group-label";label.textContent=group.title;heading.append(HrUI.icon(group.icon),label);nav.append(heading);
            for(const item of group.links) {
                const link=document.createElement("a"),text=document.createElement("span");link.href=item.url;link.title=item.title;
                text.className="nav-link-label";text.textContent=item.title;link.append(HrUI.icon(item.icon),text);
                if(item.url===location.pathname){link.className="selected";link.setAttribute("aria-current","page");nav.open=true;}
                nav.append(link);
            }
            rail.append(nav);
        }
        if(!pages.includes(cfg.page)) root.hidden=true;
    }
    function refreshed() {
        HrUI.reload(grid);
        refreshNavigation().catch(e=>toast(e.message));
        matrix().catch(e=>toast(e.message));
        toast("Changes saved.");
    }
    async function change(row,op) {
        if(busy) return;
        busy=true;
        try {
            const label=op==="status"?(row.active?"Deactivate":"Activate"):op==="archive"?"Delete":"Restore";
            if(!await HrUI.confirm(op==="archive"?HrUI.removal:{title:label+"?",message:label+' "'+row.name+'"?',label:"Yes, "+label.toLowerCase()+" it!"})) return;
            await post(row,op,{active:!row.active});refreshed();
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
            await post(current,"save",body);location.assign(base);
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
        for(const title of ["Overview","Employment","Attendance","Leaves","Salary","Documents","Responsibilities","Performance","Assets","Activity History"]){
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
    async function matrix(){
        const role=get("matrix-role");if(!role)return;
        const save=get("matrix-save");
        const table=get("access-matrix");table.replaceChildren();
        if(!role.value){save.disabled=true;return;}
        const [cells, permissions, assignments] = await Promise.all([
            request("/access/matrix/"+encodeURIComponent(role.value)),
            request("/access/permissions/list?length=1000&search="),
            request("/access/role-permissions/list?length=1000&search=")
        ]);
        const actions=["View","Create","Edit","Delete"];
        const permissionRows=(permissions.data||permissions).filter(p=>actions.includes(p.action));
        const assigned=(assignments.data||assignments).filter(p=>String(p.roleId)===String(role.value) && !p.archived);
        const byKey=new Map(permissionRows.map(p=>[p.module+"|"+p.action,p]));
        const existing=new Map(assigned.map(p=>[String(p.permissionId),p]));
        function add(values,header){const row=table.insertRow();for(const value of values){const cell=document.createElement(header?"th":"td");if(value instanceof Node)cell.append(value);else cell.textContent=value;row.append(cell);}}
        add(["Module",...actions],true);
        for(const [module,title] of Object.entries(cfg.modules)){
            const row=table.insertRow(), name=row.insertCell(); name.textContent=title;
            for(const action of actions){
                const cell=row.insertCell(), permission=byKey.get(module+"|"+action);
                if(!permission){cell.textContent="—";continue;}
                const box=document.createElement("input");box.type="checkbox";box.className="permission-check";
                box.dataset.permissionId=permission.id;box.dataset.assignmentId=existing.get(String(permission.id))?.id||"";
                box.dataset.revision=existing.get(String(permission.id))?.revision||"0";
                box.checked=existing.has(String(permission.id));box.setAttribute("aria-label",title+" "+action);cell.append(box);
            }
        }
        save.disabled=false;
        save.onclick=async()=>{
            if(!await HrUI.confirm({title:"Save permissions?",message:"Update access for this role?",label:"Save permissions"}))return;
            save.disabled=true;
            try{
                for(const box of table.querySelectorAll(".permission-check")){
                    const assignmentId=Number(box.dataset.assignmentId||0);
                    if(box.checked && !assignmentId)
                        await request("/access/role-permissions/save/0",{method:"POST",headers:{"Content-Type":"application/json",RequestVerificationToken:csrf},body:JSON.stringify({roleId:Number(role.value),permissionId:Number(box.dataset.permissionId),scope:"Company"})});
                    else if(!box.checked && assignmentId)
                        await request("/access/role-permissions/archive/"+assignmentId,{method:"POST",headers:{"Content-Type":"application/json",RequestVerificationToken:csrf},body:JSON.stringify({revision:Number(box.dataset.revision||0)})});
                }
                toast("Permissions saved.");await matrix();
            }catch(e){toast(e.message,true);save.disabled=false;}
        };
    }
    get("matrix-role")?.addEventListener("change",()=>matrix().catch(e=>toast(e.message)));
    async function matrixRoles() {
        const selector=get("matrix-role");
        const list=await request("/access/roles/list?length=100&search="+encodeURIComponent(get("matrix-search").value));
        const roles=list.data || [];
        selector.replaceChildren(...(roles.length > 1 ? [new Option("Choose a role","")] : []),...roles.map(r=>new Option(r.name+" ("+r.company+")",r.id)));
        const label=get("matrix-role-label");
        const search=get("matrix-search");
        // Do not show a choice control when the current administrator can only
        // manage one role. The reference workflow keeps the single available
        // context implicit instead of forcing an unnecessary dropdown.
        if(roles.length===1){
            selector.hidden=true;
            if(label) label.hidden=true;
            if(search) search.hidden=true;
            selector.value=String(roles[0].id);
        } else {
            selector.hidden=false;
            if(label) label.hidden=false;
            if(search) search.hidden=false;
        }
        await matrix();
    }
    if(get("matrix-search")) {
        get("matrix-search").onchange=()=>matrixRoles().catch(e=>toast(e.message));
        matrixRoles().catch(e=>toast(e.message));
    }
    matrix().catch(e=>toast(e.message));
})();
