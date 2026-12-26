(() => {
    "use strict";
    const page = document.getElementById("employee-view"), {employee, name} = page.dataset, active = page.dataset.active === "true";
    const send = (path, body) => HrUI.request("/access/" + path, {method:"POST", headers:{"Content-Type":"application/json"}, body:JSON.stringify(body)});
    const toggle = page.querySelector("[data-switch]");
    toggle?.addEventListener("click", () => HrUI.perform(toggle, async () => {
        await send("workforce/status/" + employee, {revision:Number(page.dataset.revision), active:!active});
        location.reload();
    }, active ? {title:"Set inactive?", message:name + " can no longer sign in or record attendance until you set them active again.", label:"Yes, set inactive"} :
        {title:"Set active?", message:name + " can sign in and record attendance again.", label:"Yes, set active"}));
    for (const button of page.querySelectorAll("[data-remove]"))
        button.addEventListener("click", () => HrUI.perform(button, async () => {
            await send(button.dataset.remove, {revision:Number(button.dataset.revision)});
            location.reload();
        }, HrUI.removal));
})();
