(() => {
    const history = document.querySelector(".attendance-history");
    if (!history) return;
    const cards = [...history.querySelectorAll("[data-attendance-day]")];
    const date = document.getElementById("attendance-selected-date");
    const status = document.getElementById("attendance-selected-status");
    const worked = document.getElementById("attendance-selected-worked");
    const punches = document.getElementById("attendance-selected-punches");
    let selected = cards.find(card => card.getAttribute("aria-pressed") === "true");

    function select(card) {
        selected?.setAttribute("aria-pressed", "false");
        selected = card;
        card.setAttribute("aria-pressed", "true");
        date.textContent = card.dataset.dateLabel;
        status.querySelector("[data-attendance-label]").textContent = card.dataset.attendanceLabel;
        status.dataset.category = card.dataset.category;
        worked.textContent = card.querySelector("[data-attendance-worked]").textContent;
        punches.textContent = card.dataset.punches;
    }
    for (const card of cards) card.addEventListener("click", () => select(card));

    history.addEventListener("attendance:punch", ({detail}) => {
        const card = cards.find(item => item.dataset.attendanceDay === String(detail.dayNumber));
        if (!card) return;
        card.dataset.category = detail.attendanceCategory;
        card.dataset.punches = detail.punches || "No punches recorded";
        card.dataset.attendanceLabel = detail.attendanceLabel;
        card.querySelector("[data-attendance-worked]").textContent = detail.worked;
        card.setAttribute("aria-label", card.dataset.dateLabel + ", " + detail.attendanceLabel);
        const counts = {
            present: cards.filter(item => item.dataset.category === "present").length,
            absent: cards.filter(item => item.dataset.category === "absent").length,
            other: cards.filter(item => !["present", "absent", "leave", "untracked"].includes(item.dataset.category)).length,
            leave: cards.filter(item => item.dataset.category === "leave").length
        };
        for (const total of history.querySelectorAll("[data-attendance-count]")) total.textContent = counts[total.dataset.attendanceCount];
        if (selected === card) select(card);
    });
})();
