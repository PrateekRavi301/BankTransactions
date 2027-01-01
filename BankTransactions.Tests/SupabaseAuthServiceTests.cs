using System.Net;
using System.Text;
using System.Text.Json;
using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.Extensions.Options;

namespace BankTransactions.Tests;

public sealed class SupabaseAuthServiceTests
{
    [Fact]
    public async Task SignUpSendsEmailAndPasswordAndReturnsSession()
    {
        HttpMethod? method = null;
        string? requestUri = null;
        string? apiKey = null;
        Task<string>? requestBody = null;
        var service = CreateService((request, _) =>
        {
            method = request.Method;
            requestUri = request.RequestUri!.ToString();
            apiKey = request.Headers.GetValues("apikey").Single();
            requestBody = request.Content!.ReadAsStringAsync();
            return JsonResponse("""
                {
                  "access_token": "test-access-token",
                  "refresh_token": "test-refresh-token",
                  "expires_in": 3600,
                  "user": { "id": "user-123", "email": "person@example.com" }
                }
                """);
        });

        var session = await service.SignUpAsync(
            new RegisterInput { Email = " person@example.com ", Password = "password123" },
            CancellationToken.None);

        Assert.NotNull(session);
        Assert.Equal("user-123", session.UserId);
        Assert.Equal("person@example.com", session.Email);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("https://project.example/auth/v1/signup", requestUri);
        Assert.Equal("public-anon-key", apiKey);
        using var payload = JsonDocument.Parse(await requestBody!);
        Assert.Equal("person@example.com", payload.RootElement.GetProperty("email").GetString());
        Assert.Equal("password123", payload.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task SignUpWithoutSessionReturnsConfirmationRequired()
    {
        var service = CreateService((_, _) => JsonResponse("""
            { "user": { "id": "user-123", "email": "person@example.com" } }
            """));

        var session = await service.SignUpAsync(
            new RegisterInput { Email = "person@example.com", Password = "password123" },
            CancellationToken.None);

        Assert.Null(session);
    }

    [Fact]
    public async Task SignUpDoesNotTreatAnIncompleteResponseAsConfirmationPending()
    {
        var service = CreateService((_, _) => JsonResponse("""{"user":{"id":"user-123"}}"""));

        var exception = await Assert.ThrowsAsync<SupabaseAuthException>(() =>
            service.SignUpAsync(
                new RegisterInput { Email = "person@example.com", Password = "password123" },
                CancellationToken.None));

        Assert.Equal("Supabase returned an incomplete authentication response. Check the Supabase Auth configuration.", exception.UserMessage);
    }

    [Fact]
    public async Task SignUpMapsSupabasePasswordPolicyErrorWithoutEchoingProviderBody()
    {
        const string providerBody = """{"error_code":"weak_password","msg":"secret provider details"}""";
        var service = CreateService((_, _) => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent(providerBody, Encoding.UTF8, "application/json")
        });

        var exception = await Assert.ThrowsAsync<SupabaseAuthException>(() =>
            service.SignUpAsync(
                new RegisterInput { Email = "person@example.com", Password = "password123" },
                CancellationToken.None));

        Assert.Equal("This password does not meet the Supabase password policy. Choose a stronger password.", exception.UserMessage);
        Assert.DoesNotContain("secret provider details", exception.UserMessage);
    }

    [Fact]
    public async Task SignUpGivesActionableFallbackForUnrecognizedProviderErrors()
    {
        var service = CreateService((_, _) => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("""{"msg":"sensitive response"}""", Encoding.UTF8, "application/json")
        });

        var exception = await Assert.ThrowsAsync<SupabaseAuthException>(() =>
            service.SignUpAsync(
                new RegisterInput { Email = "person@example.com", Password = "password123" },
                CancellationToken.None));

        Assert.Equal("Supabase rejected account registration. Check the Supabase Auth settings and try again.", exception.UserMessage);
        Assert.DoesNotContain("sensitive response", exception.UserMessage);
    }

    private static SupabaseAuthService CreateService(
        Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond)
    {
        var client = new HttpClient(new StubHandler(respond));
        var options = Options.Create(new SupabaseOptions
        {
            Url = "https://project.example",
            AnonKey = "public-anon-key"
        });
        return new SupabaseAuthService(client, options);
    }

    private static HttpResponseMessage JsonResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request, cancellationToken));
    }
}
