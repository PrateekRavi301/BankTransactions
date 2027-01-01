using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankTransactions.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace BankTransactions.Services;

public sealed record SupabaseSession(
    string AccessToken,
    string? RefreshToken,
    long ExpiresAt,
    string UserId,
    string Email);

public sealed class SupabaseAuthException(string userMessage) : Exception(userMessage)
{
    public string UserMessage { get; } = userMessage;
}

public sealed class SupabaseAuthService(HttpClient httpClient, IOptions<SupabaseOptions> options)
{
    private readonly SupabaseOptions _options = options.Value;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => _options.IsConfigured;

    public Task<SupabaseSession?> SignInAsync(LoginInput input, CancellationToken cancellationToken) =>
        SendForSessionAsync("token?grant_type=password", new AuthRequest(input.Email.Trim(), input.Password), cancellationToken);

    public Task<SupabaseSession?> SignUpAsync(RegisterInput input, CancellationToken cancellationToken) =>
        SendForSessionAsync("signup", new AuthRequest(input.Email.Trim(), input.Password), cancellationToken);

    public async Task<string?> GetValidAccessTokenAsync(ClaimsPrincipal principal, HttpContext context, CancellationToken cancellationToken)
    {
        var currentToken = principal.FindFirstValue("supabase:access-token");
        var expiryText = principal.FindFirstValue("supabase:expires-at");
        if (!string.IsNullOrEmpty(currentToken)
            && long.TryParse(expiryText, out var expiresAt)
            && expiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60)
            return currentToken;

        var refreshToken = principal.FindFirstValue("supabase:refresh-token");
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return null;
        }

        SupabaseSession? refreshed;
        try
        {
            refreshed = await SendForSessionAsync(
                "token?grant_type=refresh_token",
                new RefreshRequest(refreshToken),
                cancellationToken,
                failOnHttpError: false);
        }
        catch (SupabaseAuthException)
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return null;
        }
        if (refreshed is null)
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return null;
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, refreshed.UserId),
            new(ClaimTypes.Name, refreshed.Email),
            new(ClaimTypes.Email, refreshed.Email),
            new("supabase:access-token", refreshed.AccessToken),
            new("supabase:expires-at", refreshed.ExpiresAt.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
        if (!string.IsNullOrWhiteSpace(refreshed.RefreshToken))
            claims.Add(new Claim("supabase:refresh-token", refreshed.RefreshToken));

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30) });
        return refreshed.AccessToken;
    }

    public async Task SignInCookieAsync(HttpContext context, SupabaseSession session)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, session.UserId),
            new(ClaimTypes.Name, session.Email),
            new(ClaimTypes.Email, session.Email),
            new("supabase:access-token", session.AccessToken),
            new("supabase:expires-at", session.ExpiresAt.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
        if (!string.IsNullOrWhiteSpace(session.RefreshToken))
            claims.Add(new Claim("supabase:refresh-token", session.RefreshToken));

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30) });
    }

    private async Task<SupabaseSession?> SendForSessionAsync(
        string path,
        object body,
        CancellationToken cancellationToken,
        bool failOnHttpError = true)
    {
        EnsureConfigured();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.Url!.TrimEnd('/')}/auth/v1/{path}")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("apikey", _options.AnonKey);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (!failOnHttpError)
                return null;

            var isSignUp = path == "signup";
            var errorCode = await ReadErrorCodeAsync(response, cancellationToken);
            throw new SupabaseAuthException(GetUserMessage(response.StatusCode, errorCode, isSignUp));
        }

        AuthResponse? result;
        try
        {
            result = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            throw new SupabaseAuthException("Supabase returned an unreadable authentication response.");
        }

        if (string.IsNullOrWhiteSpace(result?.AccessToken))
        {
            if (path == "signup"
                && !string.IsNullOrWhiteSpace(result?.User?.Id)
                && !string.IsNullOrWhiteSpace(result.User.Email))
                return null;

            throw new SupabaseAuthException("Supabase returned an incomplete authentication response. Check the Supabase Auth configuration.");
        }

        if (string.IsNullOrWhiteSpace(result.User?.Id) || string.IsNullOrWhiteSpace(result.User.Email))
        {
            throw new SupabaseAuthException("Supabase returned an incomplete authentication response. Check the Supabase Auth configuration.");
        }

        var email = result.User.Email;
        var expiresAt = result.ExpiresAt ?? DateTimeOffset.UtcNow.AddSeconds(result.ExpiresIn ?? 3600).ToUnixTimeSeconds();
        return new SupabaseSession(result.AccessToken, result.RefreshToken, expiresAt, result.User.Id, email);
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var json = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            foreach (var propertyName in new[] { "error_code", "code" })
            {
                if (json.RootElement.TryGetProperty(propertyName, out var value)
                    && value.ValueKind == JsonValueKind.String)
                    return value.GetString();
            }
        }
        catch (JsonException)
        {
            // Provider error bodies are untrusted; the status-code fallback remains safe.
        }
        catch (IOException)
        {
            // Provider error bodies are untrusted; the status-code fallback remains safe.
        }

        return null;
    }

    private static string GetUserMessage(HttpStatusCode statusCode, string? errorCode, bool isSignUp)
    {
        var message = errorCode?.ToLowerInvariant() switch
        {
            "weak_password" => "This password does not meet the Supabase password policy. Choose a stronger password.",
            "signup_disabled" or "email_provider_disabled" => "New account registration is disabled in Supabase Auth. Enable email sign-ups in the Supabase project.",
            "over_email_send_rate_limit" or "email_rate_limit_exceeded" => "Supabase's email confirmation rate limit was reached. Wait before trying again, or review the project's Auth email settings.",
            "email_not_confirmed" => "Confirm your email address before signing in.",
            "email_address_invalid" or "validation_failed" => isSignUp
                ? "Supabase rejected this email address. Check that it is valid and review the project's Auth email settings."
                : "Email or password is incorrect.",
            "user_already_exists" or "email_exists" => "An account with this email may already exist. Try signing in instead.",
            _ => null
        };

        if (message is not null)
            return message;
        if (statusCode == HttpStatusCode.TooManyRequests)
            return "Too many authentication attempts. Wait a moment and try again.";
        if (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            return isSignUp
                ? "Supabase rejected account registration. Check the Supabase Auth settings and try again."
                : "Email or password is incorrect.";
        if ((int)statusCode == 422)
            return "Supabase rejected account registration. Check the Supabase Auth settings and try again.";
        return "Supabase authentication is temporarily unavailable. Try again later.";
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new SupabaseAuthException("Online mode is not configured. Add the Supabase URL and anon key to the application environment.");
    }

    private sealed record AuthRequest(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("password")] string Password);

    private sealed record RefreshRequest([property: JsonPropertyName("refresh_token")] string RefreshToken);

    private sealed class AuthResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; init; }

        [JsonPropertyName("expires_in")]
        public int? ExpiresIn { get; init; }

        [JsonPropertyName("expires_at")]
        public long? ExpiresAt { get; init; }

        [JsonPropertyName("user")]
        public AuthUser? User { get; init; }
    }

    private sealed class AuthUser
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("email")]
        public string? Email { get; init; }
    }
}
