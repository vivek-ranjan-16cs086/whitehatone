(() => {
    "use strict";
    const panel = document.getElementById("activity");
    const find = selector => panel.querySelector(selector);
    const body = find("tbody"), headers = [...panel.querySelectorAll("th:not(.sl-no)")];
    const keys = ["action", "browser", "platform", "address", "time"];
    const date = find("#activity-date");
    const search = find("input[type=search]"), size = find("#size");
    const prev = find("#prev"), next = find("#next"), retry = find("#retry");
    const copy = find("#copy"), csv = find("#export"), print = find("#print"), excel = find("#excel"), pdf = find("#pdf");
    const status = find("#empty"), count = find("#count");
    const pager = tablePager(find("footer"), page => { start = page * Number(size.value); reload(false); });
    let start = 0, sort = "time", direction = "desc", draw = 0, controller, timer;

    function params() {
        const query = new URLSearchParams({ sort, direction, search: search.value.trim() });
        // Send local midnights as UTC instants, including the entire final day.
        if (date.value) {
            const end = new Date(date.value + "T00:00:00");
            query.set("from", end.toISOString());
            end.setDate(end.getDate() + 1);
            query.set("to", end.toISOString());
        }
        return query;
    }

    function render(rows) {
        const fragment = document.createDocumentFragment();
        for (const row of rows) {
            const tr = document.createElement("tr"), serial = tr.insertCell();
            serial.className = "sl-no";
            serial.textContent = start + fragment.childElementCount + 1;
            keys.forEach((key, i) => {
                const cell = tr.insertCell();
                cell.hidden = headers[i].hidden;
                if (key === "action") {
                    const label = document.createElement("span"), user = document.createElement("small");
                    label.textContent = row.action;
                    user.textContent = "By " + panel.dataset.user;
                    cell.append(label, user);
                } else if (key === "time") {
                    const time = document.createElement("time");
                    time.dateTime = row.time;
                    time.textContent = new Date(row.time).toLocaleString("en-GB");
                    cell.append(time);
                } else cell.textContent = row[key];
            });
            fragment.append(tr);
        }
        body.replaceChildren(fragment);
    }

    function reload(reset = true, delay = 0) {
        if (reset) start = 0;
        clearTimeout(timer);
        controller?.abort();
        const current = ++draw;
        prev.disabled = next.disabled = copy.disabled = excel.disabled = pdf.disabled = print.disabled = csv.disabled = true;
        retry.hidden = true;
        count.textContent = "";
        pager.clear();
        body.replaceChildren();
        status.hidden = false;
        if (!date.validity.valid) {
            status.textContent = "Select a valid date.";
            return;
        }
        status.textContent = "Loading activities…";
        headers.forEach((th, i) => th.setAttribute("aria-sort", keys[i] !== sort ? "none" :
            direction === "asc" ? "ascending" : "descending"));
        timer = setTimeout(() => load(current), delay);
    }

    async function load(current) {
        controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), 15000);
        try {
            const query = params();
            query.set("start", start);
            query.set("size", size.value);
            query.set("draw", current);
            const response = await fetch("/dashboard/activity/list?" + query, { signal: controller.signal });
            if (!response.ok || response.redirected) throw new Error();
            const result = await response.json();
            if (current !== draw) return;
            if (result.draw !== current || !Array.isArray(result.data)) throw new Error();
            const total = result.recordsFiltered, end = start + result.data.length;
            if (start && start >= total) return reload();
            render(result.data);
            status.hidden = total > 0;
            status.textContent = "No matching activity.";
            pager.show(start, Number(size.value), total);
            prev.disabled = start === 0;
            next.disabled = end >= total;
            copy.disabled = excel.disabled = pdf.disabled = print.disabled = csv.disabled = !total;
        } catch {
            if (current !== draw) return;
            status.textContent = "Could not load activity. Retry or sign in again.";
            retry.hidden = false;
        } finally {
            clearTimeout(timeout);
        }
    }

    search.oninput = () => reload(true, 300);
    for (const field of [size, date]) field.onchange = () => reload();
    prev.onclick = () => { start = Math.max(0, start - Number(size.value)); reload(false); };
    next.onclick = () => { start += Number(size.value); reload(false); };
    retry.onclick = () => reload(false);

    headers.forEach((th, i) => {
        th.firstElementChild.onclick = () => {
            direction = sort === keys[i] && direction === "asc" ? "desc" : "asc";
            sort = keys[i];
            reload();
        };
        const label = document.createElement("label"), box = document.createElement("input");
        box.type = "checkbox";
        box.checked = true;
        box.onchange = () => {
            if (!box.checked && headers.filter(h => !h.hidden).length === 1) box.checked = true;
            th.hidden = !box.checked;
            for (const row of body.rows) row.cells[i + 1].hidden = th.hidden;
        };
        label.append(box, th.textContent);
        find("#columns").append(label);
    });

    function exportUrl() {
        const query = params();
        query.set("columns", headers.map((th, i) => th.hidden ? "" : i).join(""));
        return "/dashboard/activity/export?" + query;
    }
    const rows = async () => HrExport.parseCsv(await HrUI.request(exportUrl()));
    const output = (button, run) => { button.onclick = () => HrUI.perform(button, run); };
    output(copy, async () => { await HrExport.copy(await rows()); HrUI.toast("Table copied."); });
    output(excel, async () => HrExport.excel(await rows()));
    output(pdf, async () => HrExport.pdf(await rows(), "Activity log"));
    output(print, async () => HrExport.print(await rows(), "Activity log"));
    csv.onclick = () => { window.location.href = exportUrl(); };
    reload();
})();
