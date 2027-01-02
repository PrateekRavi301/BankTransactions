using System.Text;
using System.Text.Json;

namespace BankTransactions.StagingTests;

public sealed record StagingSupabaseSettings(
    string Url,
    string ProjectRef,
    string AnonKey,
    string UserAEmail,
    string UserAPassword,
    string UserBEmail,
    string UserBPassword)
{
    public const string TargetConfirmation = "I_CONFIRM_THIS_IS_A_DEDICATED_STAGING_PROJECT";

    public static readonly string[] RequiredEnvironmentVariables =
    [
        "STAGING_SUPABASE_URL",
        "STAGING_SUPABASE_PROJECT_REF",
        "STAGING_SUPABASE_ANON_KEY",
        "STAGING_TARGET_CONFIRMATION",
        "STAGING_USER_A_EMAIL",
        "STAGING_USER_A_PASSWORD",
        "STAGING_USER_B_EMAIL",
        "STAGING_USER_B_PASSWORD"
    ];

    public static bool HasCompleteEnvironment(Func<string, string?> getEnvironmentVariable) =>
        RequiredEnvironmentVariables.All(name => !string.IsNullOrWhiteSpace(getEnvironmentVariable(name)));

    public static StagingSupabaseSettings Load(Func<string, string?> getEnvironmentVariable)
    {
        var missing = RequiredEnvironmentVariables
            .Where(name => string.IsNullOrWhiteSpace(getEnvironmentVariable(name)))
            .ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException("Staging integration configuration is incomplete. Configure all required secrets in the supabase-staging GitHub environment.");

        var url = getEnvironmentVariable("STAGING_SUPABASE_URL")!;
        var projectRef = getEnvironmentVariable("STAGING_SUPABASE_PROJECT_REF")!;
        var anonKey = getEnvironmentVariable("STAGING_SUPABASE_ANON_KEY")!;
        var userAEmail = getEnvironmentVariable("STAGING_USER_A_EMAIL")!;
        var userAPassword = getEnvironmentVariable("STAGING_USER_A_PASSWORD")!;
        var userBEmail = getEnvironmentVariable("STAGING_USER_B_EMAIL")!;
        var userBPassword = getEnvironmentVariable("STAGING_USER_B_PASSWORD")!;

        if (!string.Equals(
                getEnvironmentVariable("STAGING_TARGET_CONFIRMATION"),
                TargetConfirmation,
                StringComparison.Ordinal))
            throw new InvalidOperationException("Staging integration was blocked. Confirm that the configured Supabase project is dedicated to staging.");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Port != 443
            || uri.AbsolutePath != "/"
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || !string.Equals(uri.Host, $"{projectRef}.supabase.co", StringComparison.OrdinalIgnoreCase)
            || !IsValidProjectRef(projectRef))
            throw new InvalidOperationException("Staging Supabase URL must be HTTPS and match STAGING_SUPABASE_PROJECT_REF exactly.");

        if (IsServiceRoleKey(anonKey))
            throw new InvalidOperationException("Staging tests require a Supabase anon/publishable key. Service-role keys are forbidden.");

        if (string.Equals(userAEmail, userBEmail, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Staging tests require two distinct, pre-created test-user accounts.");

        return new StagingSupabaseSettings(
            uri.GetLeftPart(UriPartial.Authority),
            projectRef,
            anonKey,
            userAEmail,
            userAPassword,
            userBEmail,
            userBPassword);
    }

    private static bool IsValidProjectRef(string projectRef) =>
        projectRef.Length is >= 1 and <= 63
        && projectRef.All(character => char.IsAsciiLetterLower(character)
            || char.IsAsciiDigit(character)
            || character == '-');

    private static bool IsServiceRoleKey(string key)
    {
        if (key.StartsWith("sb_secret_", StringComparison.OrdinalIgnoreCase))
            return true;

        var parts = key.Split('.');
        if (parts.Length != 3)
            return false;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return json.RootElement.TryGetProperty("role", out var role)
                && string.Equals(role.GetString(), "service_role", StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
