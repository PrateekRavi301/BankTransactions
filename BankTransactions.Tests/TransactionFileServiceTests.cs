using System.Text;
using BankTransactions.Models;
using BankTransactions.Services;
using ClosedXML.Excel;

namespace BankTransactions.Tests;

public sealed class TransactionFileServiceTests
{
    private readonly TransactionFileService _service = new();

    [Fact]
    public void ImportJsonAcceptsAValidTransaction()
    {
        const string json = """
            [{
              "account_number": "001234",
              "beneficiary_name": "Electric company",
              "bank_name": "Example Bank",
              "swift_code": "",
              "amount": 81.25,
              "transaction_date": "2026-03-04",
              "kind": "Expense",
              "category": "Utilities",
              "notes": "March bill"
            }]
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var result = _service.ImportJson(stream);

        Assert.Empty(result.Errors);
        var transaction = Assert.Single(result.Transactions);
        Assert.Equal("001234", transaction.AccountNumber);
        Assert.Equal(81.25m, transaction.Amount);
        Assert.Equal(new DateOnly(2026, 3, 4), transaction.Date);
    }

    [Fact]
    public void ImportJsonRejectsInvalidRowsWithoutImportingPartialData()
    {
        const string json = """
            [
              {"account_number":"123","beneficiary_name":"Good","bank_name":"Bank","amount":12,"transaction_date":"2026-03-04","kind":"Income"},
              {"account_number":"","beneficiary_name":"Bad","bank_name":"Bank","amount":-1,"transaction_date":"2026-03-04","kind":"Transfer"}
            ]
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var result = _service.ImportJson(stream);

        Assert.Empty(result.Transactions);
        Assert.NotEmpty(result.Errors);
        Assert.Contains(result.Errors, error => error.Contains("Transaction 2", StringComparison.Ordinal));
    }

    [Fact]
    public void ImportJsonRejectsMissingRequiredDate()
    {
        const string json = """
            [{"account_number":"123","beneficiary_name":"Good","bank_name":"Bank","amount":12,"kind":"Expense"}]
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var result = _service.ImportJson(stream);

        Assert.Empty(result.Transactions);
        Assert.Contains(result.Errors, error => error.Contains("transaction date", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExcelExportCanBeImportedAgainWithoutLosingTransactionValues()
    {
        var transaction = new TransactionRecord
        {
            AccountNumber = "001234",
            BeneficiaryName = "Electric company",
            BankName = "Example Bank",
            SwiftCode = "EXAMPLEXX01",
            Amount = 81.25m,
            Date = new DateOnly(2026, 3, 4),
            Kind = "Expense",
            Category = "Utilities",
            Notes = "March bill"
        };
        var bytes = _service.ExportExcel([transaction]);
        using var stream = new MemoryStream(bytes);

        var result = _service.ImportExcel(stream);

        Assert.Empty(result.Errors);
        var imported = Assert.Single(result.Transactions);
        Assert.Equal(transaction.AccountNumber, imported.AccountNumber);
        Assert.Equal(transaction.BeneficiaryName, imported.BeneficiaryName);
        Assert.Equal(transaction.Amount, imported.Amount);
        Assert.Equal(transaction.Date, imported.Date);
        Assert.Equal(transaction.Kind, imported.Kind);
        Assert.Equal(transaction.Category, imported.Category);
        Assert.Equal(transaction.Notes, imported.Notes);
    }

    [Fact]
    public void ImportExcelReportsMissingRequiredColumns()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Transactions");
        sheet.Cell("A1").Value = "Amount";
        sheet.Cell("B1").Value = "Date";
        sheet.Cell("A2").Value = 10;
        sheet.Cell("B2").Value = new DateTime(2026, 3, 4);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var result = _service.ImportExcel(stream);

        Assert.Empty(result.Transactions);
        Assert.Contains(result.Errors, error => error.Contains("Missing required Excel column", StringComparison.Ordinal));
    }

    [Fact]
    public void ImportExcelReadsNumericAmountsWithCurrencyFormatting()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Transactions");
        var headers = new[] { "Account Number", "Payee / Beneficiary", "Bank", "SWIFT / BIC", "Amount", "Date" };
        for (var index = 0; index < headers.Length; index++)
            sheet.Cell(1, index + 1).Value = headers[index];
        sheet.Cell(2, 1).Value = "001234";
        sheet.Cell(2, 2).Value = "Shop";
        sheet.Cell(2, 3).Value = "Example Bank";
        sheet.Cell(2, 4).Value = "";
        sheet.Cell(2, 5).Value = 1234.5m;
        sheet.Cell(2, 5).Style.NumberFormat.Format = "$#,##0.00";
        sheet.Cell(2, 6).Value = new DateTime(2026, 3, 4);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var result = _service.ImportExcel(stream);

        Assert.Empty(result.Errors);
        Assert.Equal(1234.5m, Assert.Single(result.Transactions).Amount);
    }

    [Fact]
    public void ImportExcelReturnsAUsefulErrorForAnInvalidWorkbook()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("not an Excel workbook"));

        var result = _service.ImportExcel(stream);

        Assert.Empty(result.Transactions);
        Assert.Contains(result.Errors, error => error.Contains("valid Excel workbook", StringComparison.Ordinal));
    }
}
