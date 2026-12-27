"use strict";
const $ = selector => document.querySelector(selector);
const menu = $("header details");
const mobile = matchMedia("(max-width:900px)");
const employeeMore = $("#employee-more");
function navigation(toggle = false) {
    const mode = mobile.matches ? "open" : "expanded";
    if (toggle) document.body.classList.toggle(mode);
    else document.body.classList.remove("open");
    $("#toggle").setAttribute("aria-expanded", document.body.classList.contains(mode));
    employeeMore?.setAttribute("aria-expanded", mobile.matches && document.body.classList.contains("open"));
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
employeeMore?.addEventListener("click", () => navigation(true));
// Both Sign out buttons submit this form. submit() below does not raise this event again.
$("#logout").addEventListener("submit", async event => {
    event.preventDefault();
    if (document.querySelector("dialog.ui-confirm")) return;
    const form = event.currentTarget;
    if (await HrUI.confirm({title:"Sign out?", message:"Are you sure you want to sign out?", label:"Yes, sign out"})) form.submit();
});
document.addEventListener("click", event => {
    if (!menu.contains(event.target)) menu.open = false;
});
document.addEventListener("keydown", event => {
    if (event.key === "Escape") {
        menu.open = false;
        navigation();
    }
});
const path = location.pathname.replace(/\/$/, "").toLowerCase();
const currentPath = path === "/attendance" ? "/attendance/punch" : path;
document.querySelectorAll("#rail nav a").forEach(link => {
    if (link.pathname === currentPath || currentPath.startsWith(link.pathname + "/") &&
        ["/attendance/employees", "/attendance/roles"].includes(link.pathname)) {
        link.classList.add("selected");
        link.setAttribute("aria-current", "page");
    }
    link.onclick = () => navigation();
});
