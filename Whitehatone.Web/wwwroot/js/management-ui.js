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
        root.querySelectorAll("main table td a, main table td button, main .tools button, main .heading :is(a,button), main .module-add").forEach(button => {
            if (button.querySelector("svg") || button.matches(".btn-close")) return;
            const word = button.textContent.trim().replace(/^\+\s*/, "").split(/\s/)[0];
            if (!actionIcons[word]) return;
            for(const node of button.childNodes) {
                if(node.nodeType===Node.TEXT_NODE){node.textContent=node.textContent.replace(/^\s*\+\s*/,"");break;}
            }
            button.prepend(icon(actionIcons[word]));
            button.classList.add("ui-action");
            if (word === "Delete") button.classList.add("ui-action-delete");
            else if (["Remove","Archive","Reject","Deactivate"].includes(word)) button.classList.add("ui-action-danger");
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
    // The one confirmation used for every delete, whatever the module.
    const removal = Object.freeze({title:"Remove?", message:"Are you sure to delete this item?", label:"Yes, delete it!"});
    function confirm({title = "Save changes?", message = "The record will be updated with the values in this form.", label = "Save changes"} = {}) {
        return new Promise(resolve => {
            const previous = document.activeElement;
            const dialog = document.createElement("dialog");
            dialog.className = "ui-confirm";
            const heading = document.createElement("h2"), copy = document.createElement("p"), actions = document.createElement("div");
            heading.id = "confirmation-title";
            heading.textContent = title;
            copy.id = "confirmation-message";
            copy.textContent = message;
            actions.className = "ui-confirm-actions";
            dialog.setAttribute("aria-labelledby", heading.id);
            dialog.setAttribute("aria-describedby", copy.id);
            const finish = accepted => {dialog.close(); dialog.remove(); previous?.focus(); resolve(accepted);};
            const choice = (text, className, accepted) => {
                const element = document.createElement("button");
                element.type = "button";
                element.className = className;
                element.textContent = text;
                element.addEventListener("click", () => finish(accepted));
                return element;
            };
            const proceed = choice(label, "ui-confirm-yes", true);
            actions.append(proceed, choice("Cancel", "ui-confirm-no", false));
            dialog.append(icon("question"), heading, copy, actions);
            dialog.addEventListener("cancel", event => {event.preventDefault(); finish(false);});
            document.body.append(dialog);
            dialog.showModal();
            proceed.focus();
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
            form.prepend(panel);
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
    // Shared list-row Delete: nothing is sent until the dialog is confirmed.
    function deleteButton({url, reload, body = () => new FormData(), done = "Record deleted."}) {
        const element = button("Delete", "trash", () => perform(element, async () => {
            await request(url, {method:"POST",body:body()});
            await reload();
            toast(done);
        }, removal));
        element.classList.add("ui-action-delete");
        return element;
    }
    async function reload(table) {
        await new Promise(resolve => table.ajax.reload(resolve, false));
        if (table.page.info().page >= table.page.info().pages && table.page.info().pages > 0) table.page("last").draw("page");
    }
    // The one list toolbar: rows per page, Copy, Excel, PDF, Print, CSV, Column visibility, filters, search, Add New.
    // The page supplies the filters and the Add New link inside [data-module-toolbar]; everything else is built here.
    // Pages without a marker decide per record, so nothing is hidden there.
    function can(action) {
        const marker = document.querySelector("[data-module-can]");
        return !marker || marker.dataset.moduleCan.split(" ").includes(action);
    }
    function toolbar(host, {rows, columns, toggle, onSize, onSearch, size = 10, exports = {}}) {
        if (!can("Create")) host.querySelector(".module-add")?.remove();
        const title = document.querySelector("main h1")?.textContent.trim() || document.title;
        const length = document.createElement("label"), select = document.createElement("select");
        length.className = "module-length";
        for (const count of [10,25,50,100]) select.add(new Option(count, count, false, count === size));
        select.setAttribute("aria-label", "Rows per page");
        select.onchange = () => onSize(Number(select.value));
        length.append("Show", select, "entries");
        const tools = document.createElement("div");
        tools.className = "module-tools";
        const actions = {
            Copy:async () => { await HrExport.copy(await rows()); toast("Table copied."); },
            Excel:async () => HrExport.excel(await rows()),
            PDF:async () => HrExport.pdf(await rows(), title),
            Print:async () => HrExport.print(await rows(), title),
            CSV:async () => HrExport.csv(await rows())
        };
        const icons = {Copy:"copy",Excel:"download",PDF:"file",Print:"print",CSV:"download"};
        for (const [name, standard] of Object.entries(actions)) {
            if (exports[name] === false) continue;
            const element = button(name, icons[name], () => perform(element, exports[name] || standard));
            tools.append(element);
        }
        const menu = document.createElement("details"), summary = document.createElement("summary"), choices = document.createElement("div");
        menu.className = "ui-column-menu";
        summary.append(icon("columns"), "Column visibility");
        columns.forEach((name, index) => {
            const label = document.createElement("label"), box = document.createElement("input");
            box.type = "checkbox"; box.checked = true;
            box.onchange = () => {
                if (!choices.querySelector("input:checked")) box.checked = true;
                toggle(index, box.checked);
            };
            label.append(box, name);
            choices.append(label);
        });
        menu.append(summary, choices);
        tools.append(menu);
        document.addEventListener("click", event => { if (!menu.contains(event.target)) menu.open = false; });
        menu.addEventListener("keydown", event => { if (event.key === "Escape") { menu.open = false; summary.focus(); } });
        const find = document.createElement("label"), search = document.createElement("input");
        find.className = "module-search";
        search.type = "search";
        search.placeholder = host.dataset.search || "Search records...";
        search.setAttribute("aria-label", search.placeholder.replace(/\.+$/, ""));
        let timer;
        search.oninput = () => { clearTimeout(timer); timer = setTimeout(() => onSearch(search.value.trim()), 250); };
        find.append(icon("search"), search);
        const filters = host.querySelector(".module-filters");
        host.prepend(length, tools);
        if (filters) filters.after(find); else tools.after(find);
        decorate();
    }
    // Rows for output: every matching record, not just the visible page, using the columns that are switched on.
    async function tableRows(table, url, loadRows) {
        const settings = table.settings()[0];
        const selected = settings.aoColumns.map((column, index) => ({column, index}))
            .filter(item => typeof item.column.mData === "string" && table.column(item.index).visible());
        if (!selected.length) throw Error("Show at least one data column first.");
        let records;
        if (loadRows) records = await loadRows();
        else if (settings.oFeatures.bServerSide) {
            records = [];
            for (let total = 1; records.length < total;) {
                const page = await request(url({...table.ajax.params(), start:records.length, length:100}));
                total = page.recordsFiltered;
                if (!page.data.length) break;
                records.push(...page.data);
            }
        } else records = table.rows({search:"applied",order:"applied"}).data().toArray();
        const value = (record, column) => {
            const raw = record[column.mData];
            if (column.mData === "active") return raw ? "Active" : "Inactive";
            return typeof raw === "boolean" ? raw ? "Yes" : "No" : String(raw ?? "").replace(/\s+/g, " ");
        };
        return [selected.map(item => table.column(item.index).header().textContent.trim()),
            ...records.map(record => selected.map(item => value(record, item.column)))];
    }
    function moduleToolbar(table, url, {loadRows, exports} = {}) {
        const host = document.querySelector("[data-module-toolbar]");
        if (!host) return;
        toolbar(host, {exports, size:table.page.len(),
            rows:() => tableRows(table, url, loadRows),
            columns:table.columns().header().toArray().map(header => header.textContent.trim()),
            toggle:(index, visible) => table.column(index).visible(visible),
            onSize:size => table.page.len(size).draw(),
            onSearch:term => table.search(term).draw()});
    }
    function grid(selector, url, columns, {tools, ...options} = {}) {
        const node = typeof selector === "string" ? document.querySelector(selector) : selector;
        const table = new DataTable(node, {
            processing:true, pageLength:10, order:[], autoWidth:false,
            layout:{topStart:null,topEnd:null,bottomStart:"info",bottomEnd:{paging:{type:"simple_numbers"}}},
            language:{emptyTable:"No records found.",zeroRecords:"No matching records.",loadingRecords:"Loading records…",processing:"Loading records…",
                info:"Showing _START_ to _END_ of _TOTAL_ entries",infoEmpty:"Showing 0 to 0 of 0 entries",paginate:{previous:"Previous",next:"Next"}},
            // DataTables treats a returned value as an XHR and aborts it on reload, so do not return the promise.
            ajax:(params, done) => { (async () => {
                try { const result = await request(typeof url==="function" ? url(params) : url); done(Array.isArray(result) ? {data:result} : result); }
                catch(error) {toast(error.message,true);done({draw:params.draw,recordsTotal:0,recordsFiltered:0,data:[]});}
            })(); },
            columns:columns.map(column => ({render:DataTable.render.text(),defaultContent:"—",...column})),
            drawCallback:() => decorate(node),
            ...options
        });
        moduleToolbar(table, url, tools);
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
    }
    window.HrUI = {can,icon,button,decorate,toast,confirm,request,showError,perform,formData,deleteButton,removal,toolbar,grid,reload};
    document.addEventListener("DOMContentLoaded",init);
})();
