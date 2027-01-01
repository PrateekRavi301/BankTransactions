(() => {
    const form = document.getElementById("transaction-form");
    const rows = document.getElementById("transaction-rows");
    const fileInput = document.getElementById("transaction-file");
    const alertBox = document.getElementById("offline-alert");
    const currency = new Intl.NumberFormat(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const csrfToken = document.querySelector('input[name="__RequestVerificationToken"]').value;
    let transactions = [];

    function showMessage(message, details = [], isError = false) {
        alertBox.replaceChildren();
        alertBox.className = `alert ${isError ? "alert-danger" : "alert-success"}`;
        const text = document.createElement("div");
        text.textContent = message;
        alertBox.append(text);
        if (details.length) {
            const list = document.createElement("ul");
            list.className = "mb-0 mt-2";
            details.slice(0, 20).forEach((detail) => {
                const item = document.createElement("li");
                item.textContent = detail;
                list.append(item);
            });
            if (details.length > 20) {
                const more = document.createElement("li");
                more.textContent = `${details.length - 20} more issue(s).`;
                list.append(more);
            }
            alertBox.append(list);
        }
        alertBox.classList.remove("d-none");
    }

    function clearMessage() {
        alertBox.classList.add("d-none");
        alertBox.replaceChildren();
    }

    function render() {
        const search = document.getElementById("transaction-search").value.trim().toLocaleLowerCase();
        const visible = transactions
            .map((transaction, index) => ({ transaction, index }))
            .filter(({ transaction }) => [
                transaction.account_number, transaction.beneficiary_name, transaction.bank_name,
                transaction.category, transaction.notes, transaction.kind, transaction.transaction_date
            ].join(" ").toLocaleLowerCase().includes(search));

        rows.replaceChildren();
        if (visible.length === 0) {
            const emptyRow = document.createElement("tr");
            const emptyCell = document.createElement("td");
            emptyCell.colSpan = 6;
            emptyCell.className = "text-secondary py-4 text-center";
            emptyCell.textContent = transactions.length ? "No transactions match your search." : "Import a file or add your first transaction.";
            emptyRow.append(emptyCell);
            rows.append(emptyRow);
        } else {
            visible.forEach(({ transaction, index }) => {
                const row = document.createElement("tr");
                const values = [
                    transaction.transaction_date,
                    transaction.beneficiary_name,
                    transaction.category || "—",
                    transaction.kind
                ];
                values.forEach((value) => {
                    const cell = document.createElement("td");
                    cell.textContent = value;
                    row.append(cell);
                });

                const amount = document.createElement("td");
                amount.className = "text-end";
                amount.textContent = currency.format(transaction.amount);
                row.append(amount);

                const actions = document.createElement("td");
                actions.className = "text-end text-nowrap";
                [["Edit", "edit"], ["Delete", "delete"]].forEach(([label, action]) => {
                    const button = document.createElement("button");
                    button.type = "button";
                    button.className = action === "delete"
                        ? "btn btn-sm btn-outline-danger ms-1"
                        : "btn btn-sm btn-outline-primary";
                    button.dataset.action = action;
                    button.dataset.index = index;
                    button.textContent = label;
                    actions.append(button);
                });
                row.append(actions);
                rows.append(row);
            });
        }

        const income = transactions.filter((item) => item.kind === "Income").reduce((sum, item) => sum + item.amount, 0);
        const expenses = transactions.filter((item) => item.kind === "Expense").reduce((sum, item) => sum + item.amount, 0);
        document.getElementById("income-total").textContent = currency.format(income);
        document.getElementById("expense-total").textContent = currency.format(expenses);
        document.getElementById("net-total").textContent = currency.format(income - expenses);
        document.getElementById("transaction-count").textContent = transactions.length;
    }

    function readForm() {
        return {
            account_number: document.getElementById("transaction-account").value.trim(),
            beneficiary_name: document.getElementById("transaction-payee").value.trim(),
            bank_name: document.getElementById("transaction-bank").value.trim(),
            swift_code: document.getElementById("transaction-swift").value.trim(),
            amount: Number(document.getElementById("transaction-amount").value),
            transaction_date: document.getElementById("transaction-date").value,
            kind: document.getElementById("transaction-kind").value,
            category: document.getElementById("transaction-category").value.trim(),
            notes: document.getElementById("transaction-notes").value.trim()
        };
    }

    function validate(transaction) {
        const errors = [];
        if (!transaction.account_number || transaction.account_number.length > 34) errors.push("Enter an account number of 1 to 34 characters.");
        if (!transaction.beneficiary_name || transaction.beneficiary_name.length > 100) errors.push("Enter a payee of 1 to 100 characters.");
        if (!transaction.bank_name || transaction.bank_name.length > 100) errors.push("Enter a bank of 1 to 100 characters.");
        if (transaction.swift_code.length > 11) errors.push("SWIFT / BIC must be 11 characters or fewer.");
        if (!Number.isFinite(transaction.amount) || transaction.amount < 0.01 || transaction.amount > 999999999.99) errors.push("Enter an amount from 0.01 to 999,999,999.99.");
        const parsedDate = new Date(`${transaction.transaction_date}T00:00:00Z`);
        if (!/^\d{4}-\d{2}-\d{2}$/.test(transaction.transaction_date)
            || Number.isNaN(parsedDate.valueOf())
            || parsedDate.toISOString().slice(0, 10) !== transaction.transaction_date) errors.push("Choose a valid transaction date.");
        if (!["Income", "Expense"].includes(transaction.kind)) errors.push("Choose Income or Expense.");
        if (transaction.category.length > 60) errors.push("Category must be 60 characters or fewer.");
        if (transaction.notes.length > 500) errors.push("Notes must be 500 characters or fewer.");
        return errors;
    }

    function resetForm() {
        form.reset();
        document.getElementById("transaction-date").value = new Date().toISOString().slice(0, 10);
        document.getElementById("transaction-kind").value = "Expense";
        document.getElementById("edit-index").value = "";
        document.getElementById("transaction-form-title").textContent = "Add a transaction";
        document.getElementById("save-transaction").textContent = "Add transaction";
        document.getElementById("cancel-edit").classList.add("d-none");
    }

    form.addEventListener("submit", (event) => {
        event.preventDefault();
        clearMessage();
        const transaction = readForm();
        const errors = validate(transaction);
        if (errors.length) {
            showMessage("Check the transaction details.", errors, true);
            return;
        }

        const editIndex = document.getElementById("edit-index").value;
        if (editIndex === "") {
            transactions.unshift(transaction);
            showMessage("Transaction added. Export your file to save a copy.");
        } else {
            transactions[Number(editIndex)] = transaction;
            showMessage("Transaction updated. Export your file to save a copy.");
        }
        resetForm();
        render();
    });

    document.getElementById("cancel-edit").addEventListener("click", resetForm);
    document.getElementById("transaction-search").addEventListener("input", render);

    rows.addEventListener("click", (event) => {
        const button = event.target.closest("button[data-action]");
        if (!button) return;
        const index = Number(button.dataset.index);
        const transaction = transactions[index];
        if (!transaction) return;

        if (button.dataset.action === "delete") {
            if (!confirm("Delete this transaction from the current page?")) return;
            transactions.splice(index, 1);
            const editing = document.getElementById("edit-index");
            if (editing.value !== "") {
                const editIndex = Number(editing.value);
                if (editIndex === index) resetForm();
                else if (editIndex > index) editing.value = editIndex - 1;
            }
            clearMessage();
            render();
            return;
        }

        document.getElementById("transaction-account").value = transaction.account_number;
        document.getElementById("transaction-payee").value = transaction.beneficiary_name;
        document.getElementById("transaction-bank").value = transaction.bank_name;
        document.getElementById("transaction-swift").value = transaction.swift_code;
        document.getElementById("transaction-amount").value = transaction.amount;
        document.getElementById("transaction-date").value = transaction.transaction_date;
        document.getElementById("transaction-kind").value = transaction.kind;
        document.getElementById("transaction-category").value = transaction.category || "";
        document.getElementById("transaction-notes").value = transaction.notes || "";
        document.getElementById("edit-index").value = index;
        document.getElementById("transaction-form-title").textContent = "Edit transaction";
        document.getElementById("save-transaction").textContent = "Save changes";
        document.getElementById("cancel-edit").classList.remove("d-none");
        form.scrollIntoView({ behavior: "smooth", block: "start" });
    });

    fileInput.addEventListener("change", async () => {
        const file = fileInput.files[0];
        fileInput.value = "";
        if (!file) return;
        if (file.size > 10 * 1024 * 1024) {
            showMessage("Files must be 10 MB or smaller.", [], true);
            return;
        }
        if (transactions.length && !confirm("Replace the transactions currently in this page? Export them first if you want to keep them.")) return;

        const formData = new FormData();
        formData.append("file", file);
        try {
            const response = await fetch("/Transactions/Import", {
                method: "POST",
                headers: { "RequestVerificationToken": csrfToken },
                body: formData
            });
            const result = await response.json();
            if (!response.ok) {
                showMessage(result.message || "The file could not be imported.", result.errors || [], true);
                return;
            }
            transactions = result.transactions;
            resetForm();
            render();
            showMessage(`Imported ${result.count} transaction(s). Export your updated file before leaving.`);
        } catch {
            showMessage("The file could not be processed. Check your connection and try again.", [], true);
        }
    });

    function download(filename, content, contentType) {
        const url = URL.createObjectURL(new Blob([content], { type: contentType }));
        const link = document.createElement("a");
        link.href = url;
        link.download = filename;
        link.click();
        URL.revokeObjectURL(url);
    }

    document.getElementById("export-json").addEventListener("click", () => {
        if (!transactions.length) {
            showMessage("Add or import at least one transaction before exporting.", [], true);
            return;
        }
        download(`transactions-${new Date().toISOString().slice(0, 10)}.json`, JSON.stringify(transactions, null, 2), "application/json");
        showMessage("JSON export downloaded.");
    });

    document.getElementById("export-xlsx").addEventListener("click", async () => {
        if (!transactions.length) {
            showMessage("Add or import at least one transaction before exporting.", [], true);
            return;
        }
        try {
            const response = await fetch("/Transactions/Export", {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    "RequestVerificationToken": csrfToken
                },
                body: JSON.stringify(transactions)
            });
            if (!response.ok) {
                const result = await response.json();
                showMessage(result.message || "The Excel file could not be exported.", result.errors || [], true);
                return;
            }
            const blob = await response.blob();
            const url = URL.createObjectURL(blob);
            const link = document.createElement("a");
            link.href = url;
            link.download = `transactions-${new Date().toISOString().slice(0, 10)}.xlsx`;
            link.click();
            URL.revokeObjectURL(url);
            showMessage("Excel workbook downloaded.");
        } catch {
            showMessage("The Excel workbook could not be created. Check your connection and try again.", [], true);
        }
    });

    render();
})();
