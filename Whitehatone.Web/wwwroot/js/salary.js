(() => {
    "use strict";
    const ui = HrUI, node = document.querySelector("[data-salary-grid]"), run = document.getElementById("salary-run");
    document.getElementById("print-payslip")?.addEventListener("click", () => print());
    // The buttons of one payroll: a draft can be recalculated and made final, a final one only reopened.
    if (run) {
        const bar = run.querySelector("[data-steps]");
        const step = (label, icon, name, message, can = "Edit", leave = false) => {
            if (!ui.can(can)) return;
            const button = ui.button(label, icon, () => ui.perform(button, async () => {
                try { await ui.request("/salary/runs/" + run.dataset.id + "/" + name, {method:"POST", body:new FormData()}); }
                catch (error) { if (name === "finalise" && /changed/.test(error.message)) setTimeout(() => location.reload(), 4000); throw error; }
                leave ? location.assign("/salary/runs") : location.reload();
            }, message && {title:label + "?", message, label:"Yes, " + label.toLowerCase()}));
            bar.prepend(button);
        };
        if (run.dataset.draft) {
            step("Delete", "trash", "delete", "The draft is removed. Salaries, advances and other entries stay.", "Delete", true);
            step("Finalise", "check", "finalise", "The amounts can no longer change, and employees can see their payslips.");
            step("Recalculate", "restore", "recalculate");
        }
        if (run.dataset.reopen) step("Reopen", "edit", "reopen", "Employees no longer see these payslips until the payroll is final again.");
    }
    if (!node) return;
    const url = node.dataset.salaryGrid, page = url.replace(/^\/salary\/|\/data$/g, "").replace(/\/\d+/, "/slips");
    const money = data => ({data, render:(value, type) => type !== "display" ? value ?? "" : value == null ? "—" : Number(value).toLocaleString("en-IN", {minimumFractionDigits:2, maximumFractionDigits:2})});
    const text = (...names) => names.map(data => ({data})), yes = value => value ? "Yes" : "No";
    let table;
    const link = (cell, label, href) => { const a = document.createElement("a"); a.className = "ui-action"; a.textContent = label; a.href = href; cell.append(a); };
    const edit = (cell, row) => { if (ui.can("Edit")) link(cell, "Edit", "/salary/" + page + "/" + row.id + "/edit"); };
    const remove = (cell, row) => { if (ui.can("Delete")) cell.append(ui.deleteButton({url:"/salary/" + page + "/" + row.id + "/delete", reload:() => ui.reload(table)})); };
    const both = (cell, row) => { edit(cell, row); remove(cell, row); };
    const pages = {
        employees:{columns:[...text("name", "company", "department"), money("monthly"), money("incomeTax"), ...text("from")],
            actions:(cell, row) => { if (ui.can("Edit") || ui.can("Create")) link(cell, "Edit", "/salary/employees/" + row.id + "/edit"); if (row.monthly != null) remove(cell, row); }},
        rules:{columns:[...text("company", "basicPercent", "hraPercent", "pfPercent", "esiPercent"), money("professionalTax"), {data:"deductAbsence", render:yes}], actions:both},
        runs:{columns:[...text("company", "month"), {data:"payDay", render:ui.when}, ...text("employees"), money("earned"), money("deductions"), money("net"), {data:"status", render:ui.statusText}],
            actions:(cell, row) => { link(cell, "View", "/salary/runs/" + row.id); if (row.status === "Draft") remove(cell, row); }},
        "runs/slips":{columns:[...text("name", "department"), money("monthly"), ...text("unpaidDays"), money("earned"), money("additions"), money("advance"), money("deductions"), money("net")],
            actions:(cell, row) => { link(cell, "View", "/salary/slips/" + row.id); if (run.dataset.draft && ui.can("Edit")) link(cell, "Edit", "/salary/slips/" + row.id + "/edit"); }},
        advances:{date:"givenOn", columns:[...text("employee", "company"), {data:"givenOn", render:ui.when}, money("amount"), money("instalment"), ...text("from"), money("recovered"), money("left"), ...text("reason")],
            actions:(cell, row) => { edit(cell, row); if (!row.recovered) remove(cell, row); }},
        adjustments:{columns:[...text("employee", "company", "month", "kind"), money("amount"), ...text("reason")], actions:both},
        my:{columns:[...text("month"), money("earned"), money("deductions"), money("net")], actions:(cell, row) => link(cell, "View", "/salary/slips/" + row.id)}
    };
    const {columns, actions, date} = pages[page];
    table = ui.grid(node, url, [...columns, {data:null, orderable:false, searchable:false, render:() => "", createdCell:(cell, _, row) => actions(cell, row)}], date ? {date} : {});
})();
