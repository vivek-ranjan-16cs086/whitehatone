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
    if (!mobile.matches) document.body.classList.toggle("expanded", sessionStorage.getItem("expanded") === "true");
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
document.querySelectorAll("[data-open]").forEach(button => button.onclick = () => {
    menu.open = false;
    navigation();
    document.getElementById(button.dataset.open).showModal();
});
document.querySelectorAll(".close").forEach(button => button.onclick = () => button.closest("dialog").close());
function section() {
    const hash = location.hash === "#activity" ? "#activity" : "#overview";
    document.querySelectorAll("nav a").forEach(link => link.classList.toggle("selected", link.pathname === location.pathname && (location.pathname === "/dashboard" ? link.hash === hash : link.hash === location.hash)));
    navigation();
}
window.onhashchange = section;
document.querySelectorAll("nav a").forEach(link => link.onclick = () => navigation());
section();
if ($("#today")) {
$("#today").textContent = new Date().toLocaleDateString("en-GB", {dateStyle:"full"});
const rows = Array.from($("tbody").rows);
const search = $("input[type=search]"), date = $("input[type=date]"), type = $("#type"), size = $("#size");
for (const row of rows) {
    const time = row.querySelector("time");
    const d = new Date(time.dateTime);
    row.dataset.day = [d.getFullYear(),String(d.getMonth()+1).padStart(2,"0"),String(d.getDate()).padStart(2,"0")].join("-");
    time.textContent = d.toLocaleString("en-GB", {dateStyle:"medium", timeStyle:"short"});
}
let page = 0, ascending = false, filtered;
function render() {
    const query = search.value.trim().toLowerCase();
    filtered = rows.filter(row => (!type.value || row.cells[0].textContent === type.value)
        && (!date.value || date.value === row.dataset.day)
        && row.textContent.toLowerCase().includes(query));
    if (ascending) filtered.reverse();
    const start = page * Number(size.value);
    const visible = filtered.slice(start, start + Number(size.value));
    $("tbody").replaceChildren(...visible);
    $("#empty").hidden = filtered.length > 0;
    $("#prev").disabled = page === 0;
    $("#next").disabled = start + visible.length >= filtered.length;
    $("#count").textContent = filtered.length ? (start+1)+"–"+(start+visible.length)+" of "+filtered.length : "0 results";
    $("#export").disabled = !filtered.length;
}
for (const input of [search,date,type,size]) input.oninput = () => { page=0; render(); };
$("#prev").onclick = () => { page--; render(); };
$("#next").onclick = () => { page++; render(); };
$("#clear").onclick = () => { search.value=date.value=type.value=""; page=0; render(); };
$("#sort").onclick = () => {
    ascending = !ascending;
    $("#sort").parentElement.setAttribute("aria-sort",ascending ? "ascending" : "descending");
    $("#sort").textContent = "Date & time " + (ascending ? "↑" : "↓");
    page=0;
    render();
};
$("#export").onclick = () => {
    const lines = filtered.map(row => Array.from(row.cells, cell =>
        '"' + (cell.querySelector("time")?.dateTime || cell.textContent).replaceAll('"','""') + '"').join(","));
    lines.unshift("Activity,Browser,Platform,IP address,Date and time (UTC)");
    const a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([lines.join("\r\n")], {type:"text/csv;charset=utf-8"}));
    a.download = "whitehatone-activity.csv";
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href),1000);
};
render();
}
