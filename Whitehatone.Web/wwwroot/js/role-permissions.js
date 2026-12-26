(() => {
    "use strict";
    const form = document.getElementById("role-access"), role = document.getElementById("role-access-role");
    const summary = document.getElementById("role-access-summary"), save = form.querySelector("[type=submit]");
    const fields = form.querySelector("fieldset");
    const cells = [...form.querySelectorAll("input[name=cells]")], masters = [...form.querySelectorAll("[data-all]")];
    const members = new Map(masters.map(master => [master, cells.filter(cell =>
        ["module", "group", "column"].every(key => !master.dataset[key] || master.dataset[key] === cell.dataset[key]))]));
    let access = null, loaded = "";
    const ticked = () => cells.filter(cell => cell.checked).map(cell => cell.value);
    const changed = () => access !== null && ticked().join() !== loaded;
    function sync() {
        for (const [master, group] of members) {
            const count = group.filter(cell => cell.checked).length;
            master.checked = count === group.length;
            master.indeterminate = count > 0 && count < group.length;
        }
        save.disabled = !access || access.locked || !changed();
        if (!access) summary.textContent = "Select a role, tick what it may do, then save.";
        else if (access.locked) summary.textContent = "This system role is protected and cannot be changed.";
        else summary.textContent = ticked().length + " of " + cells.length + " allowed" + (changed() ? " · not saved yet" : "");
    }
    function show(result) {
        access = result;
        const allowed = new Set(result?.cells);
        for (const cell of cells) cell.checked = allowed.has(cell.value);
        loaded = ticked().join();
        fields.disabled = !result || result.locked;
        sync();
    }
    // Create, Edit and the rest start from the list, so they always come with View.
    function follow(cell) {
        const view = cells.find(item => item.value === cell.dataset.module + "/View");
        if (cell.checked) view.checked = true;
        else if (cell === view) for (const item of cells) if (item.dataset.module === cell.dataset.module) item.checked = false;
    }
    form.addEventListener("change", event => {
        const box = event.target;
        if (box === role) return;
        const group = members.get(box) || [box];
        for (const cell of group) cell.checked = box.checked;
        group.forEach(follow);
        sync();
    });
    let current = "";
    async function load() {
        const wanted = role.value;
        show(null);
        current = wanted;
        history.replaceState(null, "", location.pathname + (wanted ? "?role=" + wanted : ""));
        if (!wanted) return;
        try {
            const result = await HrUI.request("/access/role-access/" + wanted);
            if (role.value === wanted) show(result);
        } catch (error) { HrUI.toast(error.message, true); }
    }
    role.addEventListener("change", async () => {
        const next = role.value;
        if (changed()) {
            role.value = current;
            if (!await HrUI.confirm({title:"Discard changes?", message:"The ticks for this role are not saved yet.", label:"Yes, discard"})) return;
            role.value = next;
        }
        await load();
    });
    form.addEventListener("submit", event => {
        event.preventDefault();
        HrUI.perform(form, async () => {
            const id = role.value;
            const result = await HrUI.request("/access/role-access/" + id, {method:"POST",
                headers:{"Content-Type":"application/json"}, body:JSON.stringify({version:access.version, cells:ticked()})});
            show(result);
            HrUI.toast("Permissions saved.");
            document.dispatchEvent(new Event("access-changed"));
        }, {title:"Update permissions?", message:role.selectedOptions[0].text, label:"Yes, update"}).finally(sync);
    });
    window.addEventListener("beforeunload", event => { if (changed()) event.preventDefault(); });
    const requested = new URLSearchParams(location.search).get("role");
    if ([...role.options].some(option => option.value === requested)) role.value = requested;
    else if (role.options.length === 2) role.selectedIndex = 1;
    load();
})();
