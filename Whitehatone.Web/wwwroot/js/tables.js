"use strict";
function tablePager(footer, go) {
    const count = footer.querySelector("span");
    const [prev, next] = footer.querySelectorAll("button");
    const group = document.createElement("div");
    group.className = "pages";
    const numbers = document.createElement("div");
    prev.textContent = "Previous";
    next.textContent = "Next";
    group.append(prev, numbers, next);
    footer.append(group);
    return {
        clear() { numbers.replaceChildren(); },
        show(start, size, total) {
            const current = Math.floor(start / size);
            const pages = Math.ceil(total / size);
            count.textContent = "Showing " + (total ? start + 1 : 0) + " to " +
                Math.min(start + size, total) + " of " + total.toLocaleString() + " entries";
            prev.disabled = !current;
            next.disabled = current + 1 >= pages;
            numbers.replaceChildren();
            const first = Math.max(1, Math.min(current - 1, pages - 5));
            const last = Math.min(pages - 2, Math.max(4, current + 1));
            for (let i = 0; i < pages; i++) {
                if (i && i !== pages - 1 && (i < first || i > last)) {
                    if (i === 1 || i === last + 1) {
                        const gap = document.createElement("i");
                        gap.textContent = "…";
                        numbers.append(gap);
                    }
                    continue;
                }
                const button = document.createElement("button");
                button.textContent = i + 1;
                if (i === current) button.setAttribute("aria-current", "page");
                button.onclick = () => go(i);
                numbers.append(button);
            }
        }
    };
}

document.querySelectorAll("main .scroll table").forEach(table => {
    if (table.closest("#activity") || table.dataset.managed) return;
    const wrap = table.closest(".scroll");
    const body = table.tBodies[0], rows = [...body.rows], headers = [...table.tHead.rows[0].cells];
    const bar = document.createElement("div"), footer = document.createElement("footer");
    bar.className = "module-toolbar";
    footer.innerHTML = '<span aria-live="polite"></span><button>Previous</button><button>Next</button>';
    wrap.before(bar);
    wrap.after(footer);
    const titles = headers.map(th => th.textContent.trim());
    let page = 0, size = 10, query = "", filtered = rows, sort = -1, direction = 1;
    const [prev, next] = footer.querySelectorAll("button");
    const pager = tablePager(footer, i => { page = i; render(); });
    function render() {
        const start = page * size;
        body.replaceChildren(...filtered.slice(start, start + size));
        pager.show(start, size, filtered.length);
    }
    if (table.closest(".attendance-punch-details")) {
        table.addEventListener("attendance:punch", ({detail}) => {
            const row = rows.find(r => r.cells[0].dataset.value === String(detail.dayNumber));
            if (!row) return;
            const status = row.cells[2];
            status.dataset.category = detail.status === "Full day" ? "present" : detail.status === "No punches" ? "absent" : "other";
            status.querySelector(".attendance-status-text").textContent = detail.status + (detail.late ? " · Late" : "");
            row.cells[3].textContent = detail.worked;
            row.cells[3].dataset.value = detail.workedMinutes;
            row.cells[4].textContent = detail.punches;
            render();
        });
    }
    prev.onclick = () => { page--; render(); };
    next.onclick = () => { page++; render(); };
    const collator = new Intl.Collator(undefined, {numeric:true, sensitivity:"base"});
    function update() {
        filtered = rows.filter(row => row.textContent.toLowerCase().includes(query));
        const value = row => row.cells[sort].dataset.value ?? row.cells[sort].textContent.trim();
        if (sort >= 0) filtered.sort((a,b) => direction * (Number.isFinite(+value(a)) && Number.isFinite(+value(b))
            ? +value(a) - +value(b) : collator.compare(value(a), value(b))));
        page = 0;
        render();
    }
    headers.forEach((th, i) => {
        const title = th.textContent;
        if (title !== "Actions") {
            const button = document.createElement("button");
            button.textContent = title;
            th.replaceChildren(button);
            button.onclick = () => {
                direction = sort === i ? -direction : 1;
                sort = i;
                headers.forEach(h => h.removeAttribute("aria-sort"));
                th.setAttribute("aria-sort", direction > 0 ? "ascending" : "descending");
                update();
            };
        }
    });
    HrUI.toolbar(bar, {
        size, columns:titles,
        rows:async () => {
            const shown = titles.map((_, i) => i).filter(i => !headers[i].hidden && titles[i] !== "Actions");
            if (!shown.length) throw Error("Show at least one data column first.");
            return [shown.map(i => titles[i]), ...filtered.map(row => shown.map(i => row.cells[i].textContent.trim().replace(/\s+/g, " ")))];
        },
        toggle:(i, visible) => { headers[i].hidden = !visible; rows.forEach(row => row.cells[i].hidden = !visible); },
        onSize:value => { size = value; page = 0; render(); },
        onSearch:value => { query = value.toLowerCase(); update(); }
    });
    render();
});
