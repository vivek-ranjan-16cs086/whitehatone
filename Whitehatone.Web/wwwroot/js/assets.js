(() => {
    "use strict";
    const ui = HrUI, node = document.querySelector("[data-asset-grid]"), page = node.dataset.assetGrid, state = document.querySelector("[data-asset-status]");
    const status = {data:"status",render:ui.statusText}, date = data => ({data,render:ui.when}), root = "/assets/" + page + "/";
    let table;
    const link = (cell, label, url) => { const a = document.createElement("a"); a.className = "ui-action"; a.textContent = label; a.href = url; cell.append(a); };
    const remove = (cell, row) => { if (ui.can("Delete")) cell.append(ui.deleteButton({url:root + row.id + "/delete", reload:() => ui.reload(table)})); };
    const pages = {
        inventory:{columns:[{data:"tag"},{data:"name"},{data:"category"},{data:"serialNumber"},{data:"company"},{data:"condition"},{data:"employee"},status], actions(cell, row) {
            if (row.status === "Available" && ui.can("Create")) link(cell, "Allocate", "/assets/allocations/add?asset=" + row.id);
            if (row.allocationId && ui.can("Edit")) link(cell, "Return", "/assets/allocations/" + row.allocationId + "/return");
            link(cell, "View", root + row.id + "/view");
            if (ui.can("Edit")) link(cell, "Edit", root + row.id + "/edit");
            remove(cell, row);
        }},
        allocations:{date:"givenOn", columns:[{data:"tag"},{data:"asset"},{data:"employee"},{data:"department"},date("givenOn"),date("dueOn"),date("returnedOn"),status], actions(cell, row) {
            if (!row.returnedOn && ui.can("Edit")) {
                link(cell, "Return", root + row.id + "/return");
                link(cell, "Edit", root + row.id + "/edit");
            }
            remove(cell, row);
        }}
    };
    const {columns, actions, date:filter} = pages[page];
    table = ui.grid(node, root + "data", [...columns, {data:null,orderable:false,searchable:false,render:() => "",createdCell:(cell, _, row) => actions(cell, row)}], {date:filter});
    state.onchange = () => { table.search.fixed("status", state.value ? (_, row) => row.status === state.value : null); table.draw(); };
})();
