(() => {
    "use strict";
    const root = document.getElementById("hr-dashboard"), form = document.getElementById("dash-filters");
    const updated = document.getElementById("dash-updated"), {company, department} = form.elements;
    const zone = "Asia/Kolkata", poll = 60000, trendEvery = 5;
    const series = [["onTime", "On time"], ["late", "Late"], ["absent", "Absent"]];
    let data = null, trend = [], days = 7, view = "chart", loadedAt = 0, sequence = 0, ticks = 0, stopped = false;

    // Every value from the server is added as text, never as markup.
    function el(tag, className, ...children) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        node.append(...children.filter(child => child != null && child !== false));
        return node;
    }
    const panel = id => document.getElementById("dash-" + id);
    const time = value => value ? new Date(value).toLocaleTimeString("en-GB", {timeZone:zone, hour:"2-digit", minute:"2-digit"}) : "–";
    const today = () => new Date(data.serverTime).toLocaleDateString("en-CA", {timeZone:zone});
    const date = (day, options) => new Date(day + "T00:00:00Z").toLocaleDateString("en-GB", {timeZone:"UTC", ...options});
    const hours = minutes => Math.floor(minutes / 60) + "h " + String(minutes % 60).padStart(2, "0") + "m";
    function when(value) {
        const day = new Date(value).toLocaleDateString("en-CA", {timeZone:zone});
        return (day === today() ? "Today" : date(day, {day:"2-digit", month:"short"})) + ", " + time(value);
    }
    const empty = text => el("li", "dash-empty", text);

    function filters() {
        for (const [select, values, all] of [[company, data.filters.companies, "All companies"], [department, data.filters.departments, "All departments"]]) {
            const chosen = select.value;
            // Keep a filter that no longer matches anybody visible, so the figures are never silently filtered.
            const options = chosen && !values.includes(chosen) ? [chosen, ...values] : values;
            select.replaceChildren(new Option(all, ""), ...options.map(value => new Option(value, value)));
            select.value = chosen;
        }
        company.closest("label").hidden = data.filters.companies.length < 2 && !company.value;
    }
    function figures() {
        const values = {...data.headcount, ...data.today};
        for (const card of root.querySelectorAll("[data-figure]")) card.querySelector("strong").textContent = (values[card.dataset.figure] ?? 0).toLocaleString("en-IN");
    }
    const worked = person => person.workedMinutes + (person.state === "In" ? Math.floor((Date.now() - loadedAt) / 60000) : 0);
    function live() {
        const host = panel("live");
        if (!host) return;
        const wanted = host.querySelector("select").value;
        const people = data.today.people.filter(person => !wanted || person.state === wanted ||
            wanted === "present" && person.firstIn || wanted === "late" && person.late);
        const rows = people.slice(0, 200).map(person => {
            const link = el("a", "", person.name);
            link.href = "/attendance/timecard?employeeId=" + person.id + "&day=" + today();
            const state = el("span", "dash-state", person.state === "In" ? "Clocked in" : person.state === "Out" ? "Clocked out" : person.state);
            state.dataset.state = person.state;
            // Somebody who missed the clock-in time is entered by HR.
            const entry = host.dataset.record && !person.firstIn && person.state === "Absent" && el("a", "ui-action", "Add entry");
            if (entry) {
                entry.href = "/attendance/manual?employeeId=" + person.id;
                entry.setAttribute("aria-label", "Add attendance entry for " + person.name);
            }
            return el("tr", "", el("td", "", link, el("small", "", person.department)),
                el("td", "", state, person.late && el("span", "dash-late", "Late")),
                el("td", "", time(person.firstIn)), el("td", "", person.state === "In" ? "–" : time(person.lastOut)),
                el("td", "", person.firstIn ? hours(worked(person)) : entry ? el("div", "dash-actions", entry) : "–"));
        });
        if (!rows.length) {
            const cell = el("td", "dash-empty", wanted ? "No employees with this status." : "No active employees match these filters.");
            cell.colSpan = 5;
            rows.push(el("tr", "", cell));
        }
        host.querySelector("tbody").replaceChildren(...rows);
        host.querySelector(".dash-note").textContent = data.today.clockedIn + " working now" +
            (data.today.notDue ? " · " + data.today.notDue + " not due yet" : "") + (people.length > 200 ? " · first 200 of " + people.length : "");
    }

    const tip = el("div", "dash-tip");
    tip.hidden = true;
    root.append(tip);
    const note = day => day.recorded ? "" : "No attendance recorded";
    function showTip(column, day) {
        tip.replaceChildren(el("strong", "", date(day.day, {weekday:"short", day:"2-digit", month:"short"})), ...series.map(([key, label]) => {
            const mark = el("i");
            mark.dataset.series = key;
            return el("div", "", mark, el("b", "", String(day[key])), label);
        }), note(day) && el("small", "", note(day)));
        tip.hidden = false;
        const box = column.getBoundingClientRect(), size = tip.getBoundingClientRect();
        tip.style.left = Math.max(8, Math.min(innerWidth - size.width - 8, box.left + box.width / 2 - size.width / 2)) + "px";
        tip.style.top = Math.max(8, box.top - size.height - 6) + "px";
    }
    function chart() {
        const host = panel("trend")?.querySelector("[data-trend]");
        if (!host) return;
        tip.hidden = true;
        const shown = trend.slice(-days), total = day => series.reduce((sum, [key]) => sum + day[key], 0);
        if (view === "table") {
            const head = el("tr", "", ...["Date", ...series.map(item => item[1]), "Note"].map(text => el("th", "", text)));
            host.replaceChildren(el("div", "dash-scroll", el("table", "", el("thead", "", head), el("tbody", "", ...[...shown].reverse().map(day =>
                el("tr", "", el("td", "", date(day.day, {weekday:"short", day:"2-digit", month:"short"})), ...series.map(([key]) => el("td", "", String(day[key]))), el("td", "", note(day))))))));
            return;
        }
        const highest = Math.max(1, ...shown.map(total));
        const power = 10 ** Math.floor(Math.log10(highest / 4 || 1)), step = Math.max(1, [1, 2, 5, 10].map(n => n * power).find(n => n * 4 >= highest));
        const top = Math.ceil(highest / step) * step;
        const plot = el("div", "dash-plot");
        for (let value = 0; value <= top; value += step) {
            const line = el("div", "dash-line", el("span", "", String(value)));
            line.style.bottom = value / top * 100 + "%";
            plot.append(line);
        }
        const columns = el("div", "dash-columns");
        shown.forEach((day, index) => {
            const stack = el("div", "dash-stack");
            stack.style.height = total(day) / top * 100 + "%";
            for (const [key] of series) if (day[key]) {
                const part = el("i");
                part.dataset.series = key;
                part.style.flexGrow = day[key];
                stack.append(part);
            }
            const labelled = days === 7 || (shown.length - 1 - index) % 5 === 0;
            const column = el("div", "dash-column", stack, el("span", "", labelled ? date(day.day, days === 7 ? {weekday:"short", day:"2-digit"} : {day:"2-digit", month:"short"}) : ""));
            column.tabIndex = 0;
            column.setAttribute("role", "img");
            column.setAttribute("aria-label", date(day.day, {weekday:"long", day:"numeric", month:"long"}) + ": " + series.map(([key, label]) => day[key] + " " + label.toLowerCase()).join(", ") + (note(day) ? ". " + note(day) : ""));
            for (const type of ["pointerenter", "focus"]) column.addEventListener(type, () => showTip(column, day));
            for (const type of ["pointerleave", "blur"]) column.addEventListener(type, () => { tip.hidden = true; });
            columns.append(column);
        });
        plot.append(columns);
        host.replaceChildren(el("div", "dash-legend", ...series.map(([key, label]) => {
            const mark = el("i");
            mark.dataset.series = key;
            return el("span", "", mark, label);
        })), plot);
    }

    const routes = {
        request:{url:id => "/attendance/admin/requests/" + id + "/decision", noun:"attendance request"},
        punch:{url:id => "/attendance/admin/punches/" + id + "/decision", noun:"attendance entry"},
        correction:{url:id => "/attendance/admin/corrections/" + id + "/decision", noun:"attendance correction"},
        leave:{url:id => "/leave/requests/" + id + "/decision", noun:"leave request"}
    };
    function decide(item, label, status) {
        const route = routes[item.kind];
        const button = HrUI.button(label, status === "Approved" ? "check" : "close", () => HrUI.perform(button, async () => {
            const body = new FormData();
            body.set("decision", status);
            try { await HrUI.request(route.url(item.id), {method:"POST", body}); }
            finally { load().catch(() => {}); }
            HrUI.toast(item.employee + ": " + route.noun + " " + status.toLowerCase() + ".");
        }, {title:label + " " + route.noun + "?", message:item.employee + " – " + item.title, label:"Yes, " + label.toLowerCase() + " it!"}), status === "Rejected");
        button.dataset.key = item.kind + item.id + status;
        return button;
    }
    function approvals() {
        const host = panel("approvals");
        if (!host) return;
        const focused = host.contains(document.activeElement) && document.activeElement.dataset.key;
        const count = host.querySelector(".dash-count");
        count.textContent = data.approvalTotal;
        count.hidden = !data.approvalTotal;
        host.querySelector("ul").replaceChildren(...(data.approvals.length ? data.approvals.map(item => el("li", "",
            el("div", "dash-text", el("strong", "", item.employee), el("span", "", item.title), item.detail && el("small", "", item.detail)),
            item.canDecide ? el("div", "dash-actions", decide(item, "Approve", "Approved"), decide(item, "Reject", "Rejected")) : null)) : [empty("Nothing is waiting for approval.")]),
            ...(data.approvalTotal > data.approvals.length ? [empty("Showing the first " + data.approvals.length + " of " + data.approvalTotal + ".")] : []));
        // Redrawing must not take the keyboard position away.
        if (focused) host.querySelector("[data-key=\"" + focused + "\"]")?.focus({preventScroll:true});
    }
    function list(id, items, none, build) {
        panel(id)?.querySelector("ul").replaceChildren(...(items?.length ? items.map(build) : [empty(none)]));
    }
    const icon = (kind, icons) => el("span", "dash-icon", HrUI.icon(icons[kind]));
    function lists() {
        list("upcoming", data.upcoming, "Nothing in the coming weeks.", item => el("li", "",
            icon(item.kind, {birthday:"person", anniversary:"briefcase"}),
            el("div", "dash-text", el("strong", "", item.title), el("small", "", item.detail)),
            el("time", "", item.day === today() ? "Today" : date(item.day, {weekday:"short", day:"2-digit", month:"short"}))));
        list("activity", data.activity, "No activity yet.", item => el("li", "",
            icon(item.kind, {attendance:"clock", request:"file", employee:"person"}),
            el("div", "dash-text", el("strong", "", item.employee), el("small", "", item.text)), el("time", "", when(item.at))));
        for (const [id, groups] of [["departments", data.departments], ["branches", data.branches]]) {
            const largest = Math.max(1, ...(groups || []).map(group => group.total));
            list(id, groups, "No active employees match these filters.", group => {
                const track = el("div", "dash-track"), fill = el("i");
                track.style.width = group.total / largest * 100 + "%";
                fill.style.width = (group.present == null ? 100 : group.present / group.total * 100) + "%";
                track.append(fill);
                return el("li", "", el("div", "dash-text", el("span", "", group.name), track),
                    el("b", "", group.present == null ? String(group.total) : group.present + " / " + group.total));
            });
        }
    }
    function render() {
        filters(); figures(); live(); chart(); approvals(); lists();
        updated.textContent = "Updated " + time(data.serverTime);
        updated.classList.remove("dash-stale");
    }
    // A decision, a filter change or Refresh reloads everything; the timer skips the 30-day history most of the time.
    async function load(automatic = false) {
        const own = ++sequence, withTrend = !automatic || ++ticks % trendEvery === 0;
        const query = new URLSearchParams({trend:withTrend});
        for (const select of [company, department]) if (select.value) query.set(select.name, select.value);
        if (automatic) query.set("auto", "1");
        else root.setAttribute("aria-busy", "true");
        try {
            const result = await HrUI.request("/dashboard/data?" + query);
            if (own !== sequence) return;
            data = result;
            loadedAt = Date.now();
            stopped = false;
            if (result.trend) trend = result.trend;
            else if (trend.length && result.today && trend.at(-1).day === today()) {
                const {present, late, absent} = result.today;
                Object.assign(trend.at(-1), {onTime:present - late, late, absent, recorded:present + absent > 0});
            }
            render();
        } catch (error) {
            if (own !== sequence) return;
            updated.textContent = data ? "Not refreshed since " + time(data.serverTime) : "Could not load";
            updated.classList.add("dash-stale");
            if (/sign in/i.test(error.message)) stopped = true;
            if (!automatic || stopped) HrUI.toast(error.message, true);
        } finally { if (own === sequence) root.setAttribute("aria-busy", "false"); }
    }
    // Do not redraw the approvals under an open confirmation.
    const refresh = () => { if (!stopped && !document.hidden && !document.querySelector("dialog[open]")) load(true); };

    form.addEventListener("submit", event => { event.preventDefault(); load(); });
    form.addEventListener("change", event => {
        if (event.target === company) department.value = "";
        const query = new URLSearchParams();
        for (const select of [company, department]) if (select.value) query.set(select.name, select.value);
        history.replaceState(null, "", location.pathname + (query.size ? "?" + query : ""));
        load();
    });
    panel("live")?.querySelector("select").addEventListener("change", () => data && live());
    root.addEventListener("click", event => {
        const button = event.target.closest("[data-show],[data-days],[data-view]");
        if (!button || !data) return;
        if (button.dataset.show) {
            const select = panel("live").querySelector("select");
            select.value = button.dataset.show;
            live();
            panel("live").scrollIntoView({block:"nearest", behavior:matchMedia("(prefers-reduced-motion:reduce)").matches ? "auto" : "smooth"});
            return;
        }
        if (button.dataset.days) days = Number(button.dataset.days);
        else view = button.dataset.view;
        for (const item of button.parentElement.children) item.setAttribute("aria-pressed", item === button);
        chart();
    });
    for (const select of [company, department]) {
        const value = new URLSearchParams(location.search).get(select.name);
        if (value) { select.add(new Option(value, value)); select.value = value; }
    }
    load();
    setInterval(refresh, poll);
    setInterval(() => { if (data?.today && !document.hidden) live(); }, 30000);
    document.addEventListener("visibilitychange", () => { if (!document.hidden && Date.now() - loadedAt > poll) refresh(); });
})();
