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
})();
