using System.ComponentModel.DataAnnotations;

namespace BankTransactions.Models;

public sealed class LoginInput
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

public sealed class RegisterInput
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    [StringLength(72, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required]
    [Compare(nameof(Password))]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class AuthPageViewModel
{
    public bool SupabaseConfigured { get; init; }
    public string? Notice { get; init; }
    public string? Error { get; init; }
}
