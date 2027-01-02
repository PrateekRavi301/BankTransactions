using System.Net;
using System.Text;
using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.Extensions.Options;

namespace BankTransactions.Tests;

public sealed class SupabaseTransactionServiceTests
{
    [Fact]
    public async Task CreateReturnsTheIdConfirmedBySupabase()
    {
        HttpMethod? method = null;
        string? requestUri = null;
        string? accessToken = null;
        string? requestBody = null;
        var service = CreateService(async (request, _) =>
        {
            method = request.Method;
            requestUri = request.RequestUri!.ToString();
            accessToken = request.Headers.Authorization?.Parameter;
            requestBody = await request.Content!.ReadAsStringAsync();
            return JsonResponse(HttpStatusCode.Created, """[{"id":42}]""");
        });

        var id = await service.CreateAsync(
            new TransactionRecord
            {
                AccountNumber = "staging-test",
                BeneficiaryName = "Test row",
                BankName = "Test bank",
                Amount = 12.34m,
                Date = new DateOnly(2026, 3, 4),
                Kind = "Expense",
                Notes = "unique-marker"
            },
            "user-123",
            "user-access-token",
            CancellationToken.None);

        Assert.Equal(42, id);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("https://project.example/rest/v1/transactions?select=id", requestUri);
        Assert.Equal("user-access-token", accessToken);
        Assert.Contains("\"user_id\":\"user-123\"", requestBody);
        Assert.Contains("\"notes\":\"unique-marker\"", requestBody);
    }

    [Fact]
    public async Task CreateFailsOnAnRlsErrorInsteadOfReturningAFalseSuccess()
    {
        var service = CreateService((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.Forbidden,
            """{"message":"provider detail must not be echoed"}""")));

        var exception = await Assert.ThrowsAsync<SupabaseApiException>(() =>
            service.CreateAsync(
                new TransactionRecord
                {
                    AccountNumber = "staging-test",
                    BeneficiaryName = "Test row",
                    BankName = "Test bank",
                    Amount = 12.34m,
                    Date = new DateOnly(2026, 3, 4),
                    Kind = "Expense"
                },
                "user-123",
                "user-access-token",
                CancellationToken.None));

        Assert.Equal(
            "Supabase denied this request. Verify that the transactions table and row-level security policies are configured.",
            exception.UserMessage);
        Assert.DoesNotContain("provider detail", exception.UserMessage);
    }

    private static SupabaseTransactionService CreateService(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        var client = new HttpClient(new StubHandler(respond));
        var options = Options.Create(new SupabaseOptions
        {
            Url = "https://project.example",
            AnonKey = "public-anon-key"
        });
        return new SupabaseTransactionService(client, options);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string body) => new(statusCode)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
