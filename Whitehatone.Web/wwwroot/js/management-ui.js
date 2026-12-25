(() => {
    "use strict";
    const pending = new WeakSet();
    function icon(name) {
        const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("aria-hidden", "true");
        svg.classList.add("ui-icon");
        const use = document.createElementNS(svg.namespaceURI, "use");
        use.setAttribute("href", "/icons/hr.svg#" + name);
        svg.append(use);
        return svg;
    }
    const actionIcons = {View:"eye",Edit:"edit",Save:"check",Update:"edit",Delete:"trash",Remove:"archive",
        Archive:"archive",Restore:"restore",Activate:"power",Deactivate:"power",Approve:"check",Reject:"close",
        Add:"plus",New:"plus",Assign:"team",Apply:"calendar",Submit:"check",Download:"download",CSV:"download",
        Excel:"download",Print:"print",Copy:"copy",Column:"columns",Import:"upload",Cancel:"close"};
    function decorate(root = document) {
        root.querySelectorAll("main table td a, main table td button, main .tools button, main .heading :is(a,button), main [data-output], main .modal-footer button, main #access-add").forEach(button => {
            if (button.querySelector("svg") || button.matches(".btn-close")) return;
            const word = button.textContent.trim().replace(/^\+\s*/, "").split(/\s/)[0];
            if (!actionIcons[word]) return;
            for(const node of button.childNodes) {
                if(node.nodeType===Node.TEXT_NODE){node.textContent=node.textContent.replace(/^\s*\+\s*/,"");break;}
            }
            button.prepend(icon(actionIcons[word]));
            button.classList.add("ui-action");
            if (["Remove","Delete","Archive","Reject","Deactivate"].includes(word)) button.classList.add("ui-action-danger");
        });
    }
    function button(label, name, callback, danger = false) {
        const element = document.createElement("button");
        element.type = "button";
        element.className = "ui-action" + (danger ? " ui-action-danger" : "");
        element.append(icon(name), document.createTextNode(label));
        element.addEventListener("click", callback);
        return element;
    }
    function toast(message, error = false) {
        let region = document.getElementById("management-toasts");
        if (!region) {
            region = document.createElement("div");
            region.id = "management-toasts";
            region.setAttribute("aria-live", "polite");
            document.body.append(region);
        }
        const item = document.createElement("div");
        item.className = "ui-toast" + (error ? " ui-toast-error" : "");
        item.append(icon(error ? "warning" : "check"), document.createTextNode(message));
        item.append(button("Dismiss", "close", () => item.remove()));
        region.append(item);
        setTimeout(() => item.remove(), error ? 12000 : 6000);
    }
    function confirm({title = "Save changes?", message = "The record will be updated with the values in this form.", label = "Save changes", danger = false} = {}) {
        return new Promise(resolve => {
            const previous = document.activeElement;
            const dialog = document.createElement("dialog");
            dialog.className = "ui-confirm";
            const heading = document.createElement("h2"), copy = document.createElement("p"), actions = document.createElement("div");
            heading.id = "confirmation-title";
            heading.textContent = title;
            copy.textContent = message;
            actions.className = "ui-confirm-actions";
            dialog.setAttribute("aria-labelledby", heading.id);
            const finish = accepted => {dialog.close(); dialog.remove(); previous?.focus(); resolve(accepted);};
            const cancel = button("Cancel", "close", () => finish(false));
            const proceed = button(label, danger ? "warning" : "check", () => finish(true), danger);
            proceed.classList.add("ui-confirm-primary");
            actions.append(cancel, proceed);
            dialog.append(icon(danger ? "warning" : "edit"), heading, copy, actions);
            dialog.addEventListener("cancel", event => {event.preventDefault(); finish(false);});
            document.body.append(dialog);
            dialog.showModal();
            cancel.focus();
        });
    }
    async function request(url, options = {}) {
        const headers = new Headers(options.headers);
        headers.set("Accept", "application/json");
        headers.set("X-Requested-With", "XMLHttpRequest");
        if (options.method && !["GET","HEAD"].includes(options.method.toUpperCase())) {
            const token = document.querySelector("input[name=__RequestVerificationToken]")?.value;
            if (token && !headers.has("RequestVerificationToken")) headers.set("RequestVerificationToken", token);
        }
        let response;
        try { response = await fetch(url, {...options, headers, credentials:"same-origin"}); }
        catch { throw Error("Connection lost. Check your connection before retrying. The request may have reached the server."); }
        const type = response.headers.get("Content-Type") || "";
        if (response.redirected || type.includes("text/html")) throw Error("Your session may have expired. Sign in again and retry.");
        const payload = response.status === 204 ? null : type.includes("json") ? await response.json() : await response.text();
        if (!response.ok) {
            const defaults = {400:"Check the form values and try again.",401:"Your session expired. Sign in again.",
                403:"You do not have permission for this action.",404:"This record is unavailable.",409:"This record changed. Reopen it before saving.",
                413:"This file is too large.",500:"The request could not be completed. Please try again."};
            const messages = payload?.errors ? Object.values(payload.errors).flat().join(" ") : null;
            throw Error(messages || payload?.message || (typeof payload === "string" && payload.length < 600 ? payload : null) || defaults[response.status] || "The request failed.");
        }
        return payload;
    }
    function showError(form, message) {
        let panel = form.querySelector("[data-form-error]");
        if (!panel) {
            panel = document.createElement("div");
            panel.dataset.formError = "";
            panel.className = "ui-form-error";
            panel.setAttribute("role", "alert");
            (form.querySelector(".modal-body") || form).prepend(panel);
        }
        panel.textContent = message || "";
        panel.hidden = !message;
        if (message) panel.scrollIntoView({block:"nearest"});
    }
    async function perform(element, operation, confirmation = null) {
        if (pending.has(element)) return;
        pending.add(element);
        const buttons = element.matches("form") ? [...element.querySelectorAll("button")] : [element];
        const states = buttons.map(b => b.disabled);
        try {
            if (confirmation && !await confirm(confirmation)) return;
            buttons.forEach(b => b.disabled = true);
            element.setAttribute("aria-busy", "true");
            if (element.matches("form")) showError(element, "");
            await operation();
        } catch (error) {
            if (element.matches("form")) showError(element, error.message);
            else toast(error.message, true);
        } finally {
            buttons.forEach((b,i) => b.disabled = states[i]);
            element.removeAttribute("aria-busy");
            pending.delete(element);
        }
    }
    function formData(form) {
        const body = new FormData(form);
        form.querySelectorAll("input[type=checkbox][name]").forEach(input => {
            if (!body.has(input.name)) body.set(input.name, "false");
        });
        return body;
    }
    function bindForm(form, {url, saved, updating = () => !!form.elements.namedItem("Id")?.value}) {
        form.addEventListener("submit", event => {
            event.preventDefault();
            if (!form.reportValidity()) return;
            perform(form, async () => {
                await request(typeof url === "function" ? url() : url, {method:"POST",body:formData(form)});
                const modal = form.closest(".modal");
                if (modal) bootstrap.Modal.getOrCreateInstance(modal).hide();
                await saved?.();
                form.reset();
                if (form.elements.namedItem("Id")) form.elements.namedItem("Id").value = "";
                toast("Changes saved.");
            }, updating() ? {} : null);
        });
    }
    async function reload(table) {
        await new Promise(resolve => table.ajax.reload(resolve, false));
        if (table.page.info().page >= table.page.info().pages && table.page.info().pages > 0) table.page("last").draw("page");
    }
    function tableTools(table, loadRows) {
        const toolbar=document.createElement("div");
        toolbar.className="ui-table-tools";
        const host=table.table().container();
        const columns=table.settings()[0].aoColumns;
        const exportColumns=()=>columns.map((column,index)=>({column,index}))
            .filter(item=>typeof item.column.mData==="string" && table.column(item.index).visible());
        async function values() {
            const rows=loadRows?await loadRows():table.rows({search:"applied",order:"applied"}).data().toArray();
            const selected=exportColumns();
            return [selected.map(item=>table.column(item.index).header().textContent.trim()),
                ...rows.map(row=>selected.map(item=>String(row[item.column.mData] ?? "").replace(/\s+/g," ")))];
        }
        let copy;
        copy=button("Copy","copy",()=>perform(copy,async()=>{
            const data=await values();await navigator.clipboard.writeText(data.map(row=>row.join("\t")).join("\n"));toast("Table copied.");
        }));
        let csv;
        csv=button("CSV","download",()=>perform(csv,async()=>{
            const data=await values();
            const quote=value=>'"'+(/^[\s]*[=+@-]/.test(value)?"'":"")+value.replaceAll('"','""')+'"';
            const url=URL.createObjectURL(new Blob(["\uFEFF"+data.map(row=>row.map(quote).join(",")).join("\r\n")],{type:"text/csv;charset=utf-8"}));
            const link=document.createElement("a");link.href=url;link.download=location.pathname.split("/").pop()+".csv";link.click();
            setTimeout(()=>URL.revokeObjectURL(url),1000);
        }));
        let print;
        print=button("Print","print",()=>perform(print,async()=>{
            const data=await values(),frame=document.createElement("iframe");frame.hidden=true;document.body.append(frame);
            const doc=frame.contentDocument;doc.title="Records";
            const table=doc.createElement("table");table.style.cssText="border-collapse:collapse;font:12px Arial;width:100%";
            data.forEach((values,index)=>{const row=table.insertRow();for(const value of values){const cell=doc.createElement(index?"td":"th");
                cell.textContent=value;cell.style.cssText="border:1px solid #ccc;padding:7px;text-align:left";row.append(cell);}});
            doc.body.append(table);frame.contentWindow.onafterprint=()=>frame.remove();frame.contentWindow.focus();frame.contentWindow.print();
        }));
        const choices=document.createElement("details"),summary=document.createElement("summary");
        choices.className="ui-column-menu";summary.append(icon("columns"),document.createTextNode("Columns"));choices.append(summary);
        columns.forEach((column,index)=>{
            const label=document.createElement("label"),input=document.createElement("input");input.type="checkbox";input.checked=true;
            input.onchange=()=>{
                if(!input.checked && table.columns(":visible").count()===1){input.checked=true;return;}
                table.column(index).visible(input.checked);
            };
            label.append(input,document.createTextNode(table.column(index).header().textContent.trim()));choices.append(label);
        });
        toolbar.append(copy,print,csv,choices);host.prepend(toolbar);
    }
    function grid(selector, url, columns, options = {}) {
        const node = typeof selector === "string" ? document.querySelector(selector) : selector;
        const table = new DataTable(node, {
            processing:true, pageLength:25, order:[], autoWidth:false,
            language:{emptyTable:"No records found.",search:"Search",lengthMenu:"Show _MENU_",processing:"Loading records…"},
            ajax:async (params, done) => {
                try { const result = await request(typeof url==="function" ? url(params) : url); done(Array.isArray(result) ? {data:result} : result); }
                catch(error) {toast(error.message,true);done({draw:params.draw,recordsTotal:0,recordsFiltered:0,data:[]});}
            },
            columns:columns.map(column => ({render:DataTable.render.text(),defaultContent:"—",...column})),
            drawCallback:() => decorate(node),
            ...options
        });
        return table;
    }
    function init() {
        decorate();
        let queued = false;
        const observer = new MutationObserver(() => {
            if (queued) return;
            queued = true;
            requestAnimationFrame(() => {queued=false; decorate();});
        });
        const main = document.querySelector("#overview > main");
        if (main) observer.observe(main,{childList:true,subtree:true});
        document.querySelectorAll(".modal").forEach(modal => {
            modal.setAttribute("tabindex","-1");
            const heading=modal.querySelector(".modal-header :is(h2,h5)");
            if(heading){heading.id ||= modal.id+"-title";modal.setAttribute("aria-labelledby",heading.id);}
            modal.querySelector(".btn-close")?.setAttribute("aria-label","Close");
        });
    }
    window.HrUI = {icon,button,decorate,toast,confirm,request,showError,perform,formData,bindForm,grid,reload,tableTools};
    document.addEventListener("DOMContentLoaded",init);
})();
