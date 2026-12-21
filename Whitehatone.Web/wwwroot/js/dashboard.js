"use strict";
const $ = selector => document.querySelector(selector);
const menu = $("details");
const mobile = matchMedia("(max-width:900px)");
function navigation(toggle = false) {
    const mode = mobile.matches ? "open" : "expanded";
    if (toggle) document.body.classList.toggle(mode);
    else document.body.classList.remove("open");
    $("#toggle").setAttribute("aria-expanded", document.body.classList.contains(mode));
}
navigation();
mobile.onchange = () => navigation();
window.addEventListener("pageshow", () => {
    if (!mobile.matches) document.body.classList.toggle("expanded", sessionStorage.getItem("expanded") !== "false");
    navigation();
});
$("#toggle").onclick = () => {
    navigation(true);
    if (!mobile.matches) sessionStorage.setItem("expanded", document.body.classList.contains("expanded"));
};
$(".shade").onclick = () => navigation();
document.addEventListener("click", event => {
    if (!menu.contains(event.target)) menu.open = false;
});
document.addEventListener("keydown", event => {
    if (event.key === "Escape") {
        menu.open = false;
        navigation();
    }
});
function section() {
    const hash = location.hash === "#activity" ? "#activity" : "#overview";
    document.querySelectorAll("nav a").forEach(link => link.classList.toggle("selected", link.pathname === location.pathname && (location.pathname === "/dashboard" ? link.hash === hash : link.hash === location.hash)));
    navigation();
}
window.onhashchange = section;
document.querySelectorAll("nav a").forEach(link => link.onclick = () => navigation());
section();
if ($("#activity")) {

const rows = Array.from($("tbody").rows);
const search = $("input[type=search]"), date = $("input[type=date]"), type = $("#type"), size = $("#size");
for (const row of rows) {
    const time = row.querySelector("time");
    const d = new Date(time.dateTime);
    row.dataset.day = [d.getFullYear(),String(d.getMonth()+1).padStart(2,"0"),String(d.getDate()).padStart(2,"0")].join("-");
    time.textContent = row.dataset.day + " " + d.toLocaleTimeString("en-GB");
}
let page = 0, ascending = false, sortIndex = 4, filtered;
const headers = Array.from($("#activity thead").rows[0].cells);
function render() {
    const query = search.value.trim().toLowerCase();
    filtered = rows.filter(row => (!type.value || row.cells[0].firstElementChild.textContent === type.value)
        && (!date.value || date.value === row.dataset.day)
        && row.textContent.toLowerCase().includes(query));
    const value = row => sortIndex === 4 ? row.querySelector("time").dateTime : row.cells[sortIndex].textContent;
    filtered.sort((a,b) => value(a).localeCompare(value(b), "en", {numeric:true}) * (ascending ? 1 : -1));
    $("#clear").hidden = !(query || date.value || type.value);
    headers.forEach((th,i) => th.setAttribute("aria-sort", i === sortIndex ? (ascending ? "ascending" : "descending") : "none"));
    const start = page * Number(size.value);
    const visible = filtered.slice(start, start + Number(size.value));
    $("tbody").replaceChildren(...visible);
    $("#empty").hidden = filtered.length > 0;
    $("#prev").disabled = page === 0;
    $("#next").disabled = start + visible.length >= filtered.length;
    $("#count").textContent = filtered.length ? (start+1)+"–"+(start+visible.length)+" of "+filtered.length : "0 results";
    $("#copy").disabled = $("#print").disabled = $("#export").disabled = !filtered.length;
}
for (const input of [search,date,type,size]) input.oninput = () => { page=0; render(); };
$("#prev").onclick = () => { page--; render(); };
$("#next").onclick = () => { page++; render(); };
$("#clear").onclick = () => { search.value=date.value=type.value=""; page=0; render(); };
headers.forEach((th,i) => {
    th.firstElementChild.onclick = () => {
        ascending = sortIndex !== i || !ascending;
        sortIndex = i;
        page = 0;
        render();
    };
    const label = document.createElement("label");
    const box = document.createElement("input");
    box.type = "checkbox";
    box.checked = true;
    box.onchange = () => {
        if (!box.checked && headers.filter(h => !h.hidden).length === 1) {
            box.checked = true;
            return;
        }
        th.hidden = !box.checked;
        for (const row of rows) row.cells[i].hidden = th.hidden;
    };
    label.append(box, th.textContent);
    $("#columns").append(label);
});
function data() {
    const visible = headers.map((th,i) => i).filter(i => !headers[i].hidden);
    return [visible.map(i => i === 4 ? "Date and time (UTC)" : headers[i].textContent),
        ...filtered.map(row => visible.map(i => {
            const cell = row.cells[i];
            return cell.querySelector("time")?.dateTime || cell.firstElementChild?.textContent || cell.textContent;
        }))];
}
$("#copy").onclick = async () => {
    try {
        await navigator.clipboard.writeText(data().map(line => line.join("\t")).join("\n"));
        $("#copy").textContent = "Copied";
    } catch {
        $("#copy").textContent = "Copy blocked";
    }
    setTimeout(() => $("#copy").textContent = "Copy", 1800);
};
$("#print").onclick = () => window.print();
$("#export").onclick = () => {
    const lines = data().map(line => line.map(value => '"' + value.replaceAll('"','""') + '"').join(","));
    const a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([lines.join("\r\n")], {type:"text/csv;charset=utf-8"}));
    a.download = "whitehatone-activity.csv";
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href),1000);
};
render();
}
