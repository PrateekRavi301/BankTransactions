using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankTransactions.Models;
using Microsoft.Extensions.Options;

namespace BankTransactions.Services;

public sealed class SupabaseApiException(string userMessage) : Exception(userMessage)
{
    public string UserMessage { get; } = userMessage;
}

public sealed class SupabaseTransactionService(HttpClient httpClient, IOptions<SupabaseOptions> options)
{
    private readonly SupabaseOptions _options = options.Value;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<TransactionRecord>> GetAllAsync(
        string userId, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            $"?select=*&user_id=eq.{Uri.EscapeDataString(userId)}&order=transaction_date.desc,created_at.desc",
            accessToken,
            cancellationToken);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<List<TransactionRecord>>(JsonOptions, cancellationToken) ?? [];
    }

    public async Task<TransactionRecord?> GetAsync(
        long id, string userId, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            $"?select=*&id=eq.{id}&user_id=eq.{Uri.EscapeDataString(userId)}",
            accessToken,
            cancellationToken);
        EnsureSuccess(response);
        var records = await response.Content.ReadFromJsonAsync<List<TransactionRecord>>(JsonOptions, cancellationToken) ?? [];
        return records.SingleOrDefault();
    }

    public async Task<long> CreateAsync(
        TransactionRecord transaction, string userId, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "?select=id",
            accessToken,
            cancellationToken,
            new TransactionPayload(transaction, userId));
        EnsureSuccess(response);

        var created = await response.Content.ReadFromJsonAsync<List<CreatedTransaction>>(
            JsonOptions, cancellationToken);
        if (created is not [{ Id: > 0 } transactionRow] || created.Count != 1)
            throw new SupabaseApiException("Supabase did not confirm the created transaction. Verify the table permissions and row-level security policies.");

        return transactionRow.Id;
    }

    public async Task<bool> UpdateAsync(
        TransactionRecord transaction, string userId, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Patch,
            $"?id=eq.{transaction.Id}&user_id=eq.{Uri.EscapeDataString(userId)}&select=id",
            accessToken,
            cancellationToken,
            new TransactionPayload(transaction, null));
        EnsureSuccess(response);
        return await HasRowsAsync(response, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        long id, string userId, string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Delete,
            $"?id=eq.{id}&user_id=eq.{Uri.EscapeDataString(userId)}&select=id",
            accessToken,
            cancellationToken);
        EnsureSuccess(response);
        return await HasRowsAsync(response, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string query,
        string accessToken,
        CancellationToken cancellationToken,
        TransactionPayload? payload = null)
    {
        if (!_options.IsConfigured)
            throw new SupabaseApiException("Online mode is not configured. Add the Supabase URL and anon key to the application environment.");

        using var request = new HttpRequestMessage(method, $"{_options.Url!.TrimEnd('/')}/rest/v1/transactions{query}");
        request.Headers.Add("apikey", _options.AnonKey);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        if (payload is not null)
            request.Content = JsonContent.Create(payload, options: JsonOptions);
        return await httpClient.SendAsync(request, cancellationToken);
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        throw new SupabaseApiException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Your online session expired. Sign in again.",
            HttpStatusCode.Forbidden => "Supabase denied this request. Verify that the transactions table and row-level security policies are configured.",
            HttpStatusCode.TooManyRequests => "Supabase rate limit reached. Wait a moment and try again.",
            _ => "The online transaction request failed. Verify your Supabase setup and try again."
        });
    }

    private static async Task<bool> HasRowsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(content))
            return response.StatusCode != HttpStatusCode.NoContent;

        try
        {
            using var json = JsonDocument.Parse(content);
            return json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            throw new SupabaseApiException("Supabase returned an unreadable transaction response.");
        }
    }

    private sealed class TransactionPayload
    {
        public TransactionPayload(TransactionRecord transaction, string? userId)
        {
            UserId = userId;
            AccountNumber = transaction.AccountNumber;
            BeneficiaryName = transaction.BeneficiaryName;
            BankName = transaction.BankName;
            SwiftCode = transaction.SwiftCode;
            Amount = transaction.Amount;
            Date = transaction.Date;
            Kind = transaction.Kind;
            Category = transaction.Category;
            Notes = transaction.Notes;
        }

        [JsonPropertyName("user_id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserId { get; }

        [JsonPropertyName("account_number")]
        public string AccountNumber { get; }

        [JsonPropertyName("beneficiary_name")]
        public string BeneficiaryName { get; }

        [JsonPropertyName("bank_name")]
        public string BankName { get; }

        [JsonPropertyName("swift_code")]
        public string SwiftCode { get; }

        [JsonPropertyName("amount")]
        public decimal Amount { get; }

        [JsonPropertyName("transaction_date")]
        public DateOnly Date { get; }

        [JsonPropertyName("kind")]
        public string Kind { get; }

        [JsonPropertyName("category")]
        public string Category { get; }

        [JsonPropertyName("notes")]
        public string Notes { get; }
    }

    private sealed class CreatedTransaction
    {
        [JsonPropertyName("id")]
        public long Id { get; init; }
    }
}
