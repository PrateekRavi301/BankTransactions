using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using BankTransactions.Models;

namespace BankTransactions.Services;

public sealed record ImportResult(
    IReadOnlyList<TransactionRecord> Transactions,
    IReadOnlyList<string> Errors);

public sealed class TransactionFileService
{
    public const int MaximumTransactions = 5_000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
    };

    private static readonly Dictionary<string, string[]> HeaderAliases = new(StringComparer.Ordinal)
    {
        ["account_number"] = ["accountnumber", "account"],
        ["beneficiary_name"] = ["beneficiaryname", "payee", "payee_name", "payeebeneficiary"],
        ["bank_name"] = ["bankname", "bank"],
        ["swift_code"] = ["swiftcode", "bic", "swiftbic"],
        ["amount"] = ["amount"],
        ["transaction_date"] = ["date", "transactiondate"],
        ["kind"] = ["type", "direction", "transactiontype"],
        ["category"] = ["category"],
        ["notes"] = ["note", "description"]
    };

    public ImportResult ImportJson(Stream stream)
    {
        List<TransactionRecord>? records;
        try
        {
            records = JsonSerializer.Deserialize<List<TransactionRecord>>(stream, JsonOptions);
        }
        catch (JsonException)
        {
            return new ImportResult([], ["The JSON file is invalid. Export a transaction file to see the supported format."]);
        }

        if (records is null)
            return new ImportResult([], ["The JSON file must contain an array of transactions."]);

        return Validate(records, "Transaction");
    }

    public ImportResult ImportExcel(Stream stream)
    {
        try
        {
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheets.FirstOrDefault();
            var range = sheet?.RangeUsed();
            if (sheet is null || range is null || range.RowCount() < 2)
                return new ImportResult([], ["The Excel file must have a header row and at least one transaction."]);
            if (range.RowCount() > MaximumTransactions + 1 || range.ColumnCount() > 100)
                return new ImportResult([], [$"Excel files can contain at most {MaximumTransactions:N0} transactions and 100 columns."]);

            var headerColumns = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var column = 1; column <= range.ColumnCount(); column++)
            {
                var header = NormalizeHeader(range.Cell(1, column).GetString());
                var field = HeaderAliases.FirstOrDefault(pair =>
                    pair.Key == header || pair.Value.Contains(header, StringComparer.Ordinal)).Key;
                if (field is not null)
                    headerColumns[field] = column;
            }

            var requiredFields = new[] { "account_number", "beneficiary_name", "bank_name", "swift_code", "amount", "transaction_date" };
            var missing = requiredFields.Where(field => !headerColumns.ContainsKey(field)).ToArray();
            if (missing.Length > 0)
                return new ImportResult([], [$"Missing required Excel column(s): {string.Join(", ", missing)}."]);

            var records = new List<TransactionRecord>();
            var errors = new List<string>();
            for (var row = 2; row <= range.RowCount(); row++)
            {
                var worksheetRow = range.FirstRow().RowNumber() + row - 1;
                if (range.Row(row).Cells().All(cell => cell.IsEmpty()))
                    continue;

                IXLCell Cell(string field) => headerColumns.TryGetValue(field, out var column)
                    ? sheet.Cell(worksheetRow, range.FirstColumn().ColumnNumber() + column - 1)
                    : sheet.Cell(worksheetRow, 1);
                string Text(string field) => headerColumns.ContainsKey(field)
                    ? Cell(field).GetFormattedString().Trim()
                    : "";

                var amountCell = Cell("amount");
                var amountText = amountCell.GetFormattedString();
                if (!amountCell.TryGetValue<decimal>(out var amount)
                    && !decimal.TryParse(amountText, NumberStyles.Currency, CultureInfo.CurrentCulture, out amount)
                    && !decimal.TryParse(amountText, NumberStyles.Currency, CultureInfo.InvariantCulture, out amount))
                {
                    errors.Add($"Row {worksheetRow}: amount must be a valid number.");
                    continue;
                }

                var dateText = Text("transaction_date");
                if (!DateOnly.TryParse(dateText, CultureInfo.CurrentCulture, out var date)
                    && !DateOnly.TryParse(dateText, CultureInfo.InvariantCulture, out date))
                {
                    errors.Add($"Row {worksheetRow}: date must be a valid date.");
                    continue;
                }

                records.Add(new TransactionRecord
                {
                    AccountNumber = Text("account_number"),
                    BeneficiaryName = Text("beneficiary_name"),
                    BankName = Text("bank_name"),
                    SwiftCode = Text("swift_code"),
                    Amount = amount,
                    Date = date,
                    Kind = Text("kind") is { Length: > 0 } kind ? kind : "Expense",
                    Category = Text("category"),
                    Notes = Text("notes")
                });
            }

            var validated = Validate(records, "Row");
            errors.AddRange(validated.Errors);
            return new ImportResult(validated.Transactions, errors);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or OpenXmlPackageException or FormatException)
        {
            return new ImportResult([], ["The file could not be read as a valid Excel workbook."]);
        }
    }

    public byte[] ExportExcel(IReadOnlyCollection<TransactionRecord> records)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Transactions");
        var headers = new[]
        {
            "Account Number", "Payee / Beneficiary", "Bank", "SWIFT / BIC",
            "Amount", "Date", "Type", "Category", "Notes"
        };
        for (var column = 0; column < headers.Length; column++)
            sheet.Cell(1, column + 1).Value = headers[column];

        var row = 2;
        foreach (var transaction in records)
        {
            sheet.Cell(row, 1).Value = transaction.AccountNumber;
            sheet.Cell(row, 2).Value = transaction.BeneficiaryName;
            sheet.Cell(row, 3).Value = transaction.BankName;
            sheet.Cell(row, 4).Value = transaction.SwiftCode;
            sheet.Cell(row, 5).Value = transaction.Amount;
            sheet.Cell(row, 6).Value = transaction.Date.ToDateTime(TimeOnly.MinValue);
            sheet.Cell(row, 6).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Cell(row, 7).Value = transaction.Kind;
            sheet.Cell(row, 8).Value = transaction.Category;
            sheet.Cell(row, 9).Value = transaction.Notes;
            row++;
        }

        sheet.Columns().AdjustToContents();
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    public static IReadOnlyList<string> ValidateRecord(TransactionRecord? record)
    {
        if (record is null)
            return ["The transaction must be a JSON object."];

        record.AccountNumber ??= "";
        record.BeneficiaryName ??= "";
        record.BankName ??= "";
        record.SwiftCode ??= "";
        record.Kind ??= "";
        record.Category ??= "";
        record.Notes ??= "";
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(record, new ValidationContext(record), errors, validateAllProperties: true);
        return errors.Select(error => error.ErrorMessage ?? "The transaction is invalid.").ToArray();
    }

    private static ImportResult Validate(IReadOnlyList<TransactionRecord> records, string label)
    {
        if (records.Count > MaximumTransactions)
            return new ImportResult([], [$"A file can contain at most {MaximumTransactions:N0} transactions."]);

        var valid = new List<TransactionRecord>(records.Count);
        var errors = new List<string>();
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index] is null)
            {
                errors.Add($"{label} {index + 1}: the transaction must be a JSON object.");
                continue;
            }

            var recordErrors = ValidateRecord(records[index]);
            if (recordErrors.Count == 0)
            {
                records[index].Id = null;
                valid.Add(records[index]);
                continue;
            }

            errors.AddRange(recordErrors.Select(error => $"{label} {index + 1}: {error}"));
        }

        return errors.Count == 0 ? new ImportResult(valid, []) : new ImportResult([], errors);
    }

    private static string NormalizeHeader(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
