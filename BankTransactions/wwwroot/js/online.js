(() => {
    const search = document.getElementById("online-search");
    const rows = Array.from(document.querySelectorAll(".online-transaction-row"));
    const emptyRow = document.querySelector("[data-empty-row]");

    search.addEventListener("input", () => {
        const query = search.value.trim().toLocaleLowerCase();
        let visibleCount = 0;
        rows.forEach((row) => {
            const isVisible = row.textContent.toLocaleLowerCase().includes(query);
            row.hidden = !isVisible;
            if (isVisible) visibleCount++;
        });

        if (emptyRow) {
            emptyRow.hidden = visibleCount > 0;
            if (rows.length > 0 || query) {
                emptyRow.querySelector("td").textContent = "No transactions match your search.";
            }
        }
    });
})();
