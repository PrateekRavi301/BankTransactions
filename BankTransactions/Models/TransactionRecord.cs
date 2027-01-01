using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace BankTransactions.Models;

public sealed class TransactionRecord : IValidatableObject
{
    [JsonPropertyName("id")]
    public long? Id { get; set; }

    [JsonPropertyName("account_number")]
    [Display(Name = "Account number")]
    [Required]
    [StringLength(34)]
    public string AccountNumber { get; set; } = "";

    [JsonPropertyName("beneficiary_name")]
    [Display(Name = "Payee / beneficiary")]
    [Required]
    [StringLength(100)]
    public string BeneficiaryName { get; set; } = "";

    [JsonPropertyName("bank_name")]
    [Display(Name = "Bank")]
    [Required]
    [StringLength(100)]
    public string BankName { get; set; } = "";

    [JsonPropertyName("swift_code")]
    [Display(Name = "SWIFT / BIC")]
    [StringLength(11)]
    public string SwiftCode { get; set; } = "";

    [JsonPropertyName("amount")]
    [Range(typeof(decimal), "0.01", "999999999.99")]
    public decimal Amount { get; set; }

    [JsonPropertyName("transaction_date")]
    [Display(Name = "Date")]
    [Required]
    public DateOnly Date { get; set; }

    [JsonPropertyName("kind")]
    [Display(Name = "Type")]
    [Required]
    [RegularExpression("^(Income|Expense)$", ErrorMessage = "Choose Income or Expense.")]
    public string Kind { get; set; } = "Expense";

    [JsonPropertyName("category")]
    [StringLength(60)]
    public string Category { get; set; } = "";

    [JsonPropertyName("notes")]
    [StringLength(500)]
    public string Notes { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Date == default)
            yield return new ValidationResult("Choose a transaction date.", [nameof(Date)]);
    }
}
