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

        var refreshed = await SendForSessionAsync(
            "token?grant_type=refresh_token",
            new RefreshRequest(refreshToken),
            cancellationToken,
            failOnHttpError: false);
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

            throw new SupabaseAuthException(response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Too many sign-in attempts. Wait a moment and try again.",
                HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized => path.StartsWith("token?grant_type=password", StringComparison.Ordinal)
                    ? "Email or password is incorrect."
                    : "The account could not be created. Check the email and password, or sign in if you already have an account.",
                _ => "Supabase authentication is temporarily unavailable. Try again later."
            });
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

        if (string.IsNullOrWhiteSpace(result?.AccessToken) || string.IsNullOrWhiteSpace(result.User?.Id))
            return null;

        var email = result.User.Email;
        if (string.IsNullOrWhiteSpace(email))
            throw new SupabaseAuthException("Supabase did not return an email address for this account.");

        var expiresAt = result.ExpiresAt ?? DateTimeOffset.UtcNow.AddSeconds(result.ExpiresIn ?? 3600).ToUnixTimeSeconds();
        return new SupabaseSession(result.AccessToken, result.RefreshToken, expiresAt, result.User.Id, email);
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
