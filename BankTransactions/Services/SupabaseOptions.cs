namespace BankTransactions.Services;

public sealed class SupabaseOptions
{
    public string? Url { get; set; }
    public string? AnonKey { get; set; }

    public bool IsConfigured =>
        Uri.TryCreate(Url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrWhiteSpace(AnonKey);
}
