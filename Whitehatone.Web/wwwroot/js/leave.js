(() => {
    "use strict";
    const ui = HrUI, node = document.querySelector("[data-leave-grid]"), form = document.querySelector("[data-admin-form]");
    if (node) {
        const page = node.dataset.leaveGrid, days = value => value ?? "No limit", yes = value => value ? "Yes" : "No", weekdays = ["Sunday","Monday","Tuesday","Wednesday","Thursday","Friday","Saturday"];
        const status = {data:"status",render:ui.statusText}, date = data => ({data,render:ui.when});
        let table;
        const link = (cell, url) => { const a = document.createElement("a"); a.className = "ui-action"; a.textContent = "Edit"; a.href = url; cell.append(a); };
        const remove = (cell, url) => cell.append(ui.deleteButton({url, reload:() => ui.reload(table)}));
        function decide(cell, row, label, value, icon, url = "/leave/requests/" + row.id + "/decision") {
            const button = ui.button(label, icon, () => ui.perform(button, async () => {
                const body = new FormData(); body.set("decision", value);
                await ui.request(url, {method:"POST", body});
                await ui.reload(table);
                ui.toast("Leave " + value.toLowerCase() + ".");
            }, {title:label + " leave?", message:(row.employee ? row.employee + " – " : "") + row.policy + ", " + row.days + (row.days === 1 ? " day" : " days") + " from " + ui.when(row.startDate) + ".", label:"Yes, " + label.toLowerCase() + " it!"}), value !== "Approved");
            cell.append(button);
        }
        const pages = {
            requests:{date:"startDate", columns:[{data:"employee"},{data:"policy"},date("startDate"),date("endDate"),{data:"days"},{data:"reason"},status], actions(cell, row) {
                if (row.status === "Pending" && ui.can("Edit")) {
                    if (row.canDecide) { decide(cell, row, "Approve", "Approved", "check"); decide(cell, row, "Reject", "Rejected", "close"); }
                    link(cell, "/leave/requests/" + row.id + "/edit");
                }
                if (row.status === "Approved" && row.canDecide && ui.can("Edit")) decide(cell, row, "Cancel", "Cancelled", "close");
                if (row.status !== "Approved" && ui.can("Delete")) remove(cell, "/leave/requests/" + row.id + "/delete");
            }},
            balances:{columns:[{data:"employee"},{data:"company"},{data:"department"},{data:"policy"},{data:"entitled"},{data:"carried"},{data:"adjusted"},{data:"used"},{data:"pending"},{data:"left",render:days}], actions(cell, row) {
                if (row.left != null && ui.can("Edit")) link(cell, "/leave/balances/edit?employeeId=" + row.employeeId + "&policyId=" + row.policyId + "&year=" + year.value);
            }},
            policies:{columns:[{data:"name"},{data:"company"},{data:"paid",render:yes},{data:"daysPerYear",render:(value, type, row) => row.paid ? value : "No limit"},{data:"carryForward"},{data:"maxDays",render:days},{data:"halfDay",render:yes},
                {data:"active",render:(value, type) => type === "display" ? ui.status(value).outerHTML : value ? "Active" : "Inactive"}], actions(cell, row) {
                if (ui.can("Edit")) link(cell, "/leave/policies/" + row.id + "/edit");
                if (ui.can("Delete")) remove(cell, "/leave/policies/" + row.id + "/delete");
            }},
            holidays:{date:"day", columns:[{data:"name"},{data:"kind"},{data:"day",render:(value, type) => value ? ui.when(value, type) : type === "display" ? "Every week" : ""},
                {data:"weekday",render:(value, type, row) => weekdays[value ?? new Date(row.day + "T00:00:00Z").getUTCDay()]},{data:"company"}], actions(cell, row) {
                if (ui.can("Edit")) link(cell, "/leave/holidays/" + row.id + "/edit");
                if (ui.can("Delete")) remove(cell, "/leave/holidays/" + row.id + "/delete");
            }},
            my:{date:"startDate", columns:[{data:"policy"},date("startDate"),date("endDate"),{data:"days"},{data:"reason"},status], actions(cell, row) {
                if (row.status === "Pending") decide(cell, row, "Cancel", "Cancelled", "close", "/leave/my/" + row.id + "/cancel");
            }}
        };
        const {columns, actions, date:filter} = pages[page], year = document.querySelector("[data-leave-year]"), state = document.querySelector("[data-leave-status]");
        table = ui.grid(node, () => "/leave/" + page + "/data" + (year ? "?year=" + year.value : ""),
            [...columns, {data:null,orderable:false,searchable:false,render:() => "",createdCell:(cell, _, row) => actions(cell, row)}], {date:filter});
        if (year) year.onchange = () => ui.reload(table);
        if (state) state.onchange = () => { table.search.fixed("status", state.value ? (_, row) => row.status === state.value : null); table.draw(); };
    }
    if (form) {
        const field = name => form.elements.namedItem(name);
        const show = (selector, visible) => form.querySelectorAll(selector).forEach(label => {
            label.hidden = !visible;
            label.querySelector("input,select").disabled = !visible;
        });
        const update = () => {
            if (field("Paid")) show("[data-paid]", field("Paid").value === "true");
            if (field("Kind")) { const weekly = field("Kind").value === "Weekly off"; show("[data-weekly]", weekly); show("[data-dated]", !weekly); }
            const kind = field("PolicyId");
            if (!kind || kind.type === "hidden") return;
            // Only the leave types that apply to the chosen employee.
            const allowed = field("EmployeeId")?.selectedOptions[0]?.dataset.policies?.split(" ");
            for (const option of kind.options) if (option.value) option.hidden = option.disabled = !!allowed && !allowed.includes(option.value);
            if (kind.selectedOptions[0]?.disabled) kind.value = "";
            const half = field("HalfDay"), halves = kind.selectedOptions[0]?.dataset.half !== "no";
            half.options[1].disabled = !halves;
            if (!halves) half.value = "false";
            if (half.value === "true") field("EndDate").value = field("StartDate").value;
            field("EndDate").readOnly = half.value === "true";
            field("EndDate").min = field("StartDate").value;
        };
        form.addEventListener("change", event => {
            if (event.target.name === "StartDate" && field("EndDate").value < event.target.value) field("EndDate").value = event.target.value;
            update();
        });
        update();
    }
})();
