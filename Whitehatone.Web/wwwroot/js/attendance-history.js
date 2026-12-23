(() => {
    const history = document.querySelector(".attendance-history");
    if (!history) return;
    const cards = [...history.querySelectorAll("[data-attendance-day]")];
    const date = document.getElementById("attendance-selected-date");
    const status = document.getElementById("attendance-selected-status");
    const worked = document.getElementById("attendance-selected-worked");
    const punches = document.getElementById("attendance-selected-punches");
    const codes = {present: "P", half: "HD", absent: "A", incomplete: "!", pending: "–"};
    let selected = cards.find(card => card.getAttribute("aria-pressed") === "true");

    function select(card) {
        selected?.setAttribute("aria-pressed", "false");
        selected = card;
        card.setAttribute("aria-pressed", "true");
        date.textContent = card.dataset.dateLabel;
        status.textContent = card.querySelector("[data-attendance-label]").textContent;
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
        card.querySelector("[data-attendance-code]").textContent = codes[detail.attendanceCategory];
        card.querySelector("[data-attendance-label]").textContent = detail.attendanceLabel;
        card.querySelector("[data-attendance-worked]").textContent = detail.worked;
        card.setAttribute("aria-label", card.dataset.dateLabel + ", " + detail.attendanceLabel);
        for (const total of history.querySelectorAll("[data-attendance-count]")) {
            total.textContent = cards.filter(item => item.dataset.category === total.dataset.attendanceCount).length;
        }
        if (selected === card) select(card);
    });
})();
