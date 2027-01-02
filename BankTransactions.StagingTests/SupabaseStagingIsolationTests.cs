using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.Extensions.Options;

namespace BankTransactions.StagingTests;

public sealed class SupabaseStagingIsolationTests
{
    [StagingSupabaseFact]
    public async Task AuthenticatedUsersCanManageOnlyTheirOwnTransactions()
    {
        var settings = StagingSupabaseSettings.Load(Environment.GetEnvironmentVariable);
        var options = Options.Create(new SupabaseOptions { Url = settings.Url, AnonKey = settings.AnonKey });
        using var authHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var transactionHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var rlsHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var authService = new SupabaseAuthService(authHttpClient, options);
        var transactionService = new SupabaseTransactionService(transactionHttpClient, options);

        await VerifyStagingGuardAsync(rlsHttpClient, settings);
        var userA = await SignInAsync(authService, settings.UserAEmail, settings.UserAPassword);
        var userB = await SignInAsync(authService, settings.UserBEmail, settings.UserBPassword);
        Assert.NotEqual(userA.UserId, userB.UserId);

        var marker = $"staging-ci:{Guid.NewGuid():N}";
        var existingRows = await transactionService.GetAllAsync(userA.UserId, userA.AccessToken, CancellationToken.None);
        Assert.DoesNotContain(existingRows, transaction => transaction.Notes == marker);

        long? transactionId = null;
        var cleanupArmed = false;
        try
        {
            var transaction = new TransactionRecord
            {
                AccountNumber = "STAGING-TEST",
                BeneficiaryName = "Automated staging test",
                BankName = "Test bank",
                SwiftCode = "",
                Amount = 12.34m,
                Date = DateOnly.FromDateTime(DateTime.UtcNow),
                Kind = "Expense",
                Category = "Automated test",
                Notes = marker
            };

            cleanupArmed = true;
            transactionId = await transactionService.CreateAsync(
                transaction, userA.UserId, userA.AccessToken, CancellationToken.None);

            var ownerRead = await transactionService.GetAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None);
            Assert.NotNull(ownerRead);
            Assert.Equal(marker, ownerRead.Notes);
            Assert.Equal(transaction.Amount, ownerRead.Amount);

            Assert.Empty(await ReadRowsByIdAsync(
                rlsHttpClient, settings, userB.AccessToken, transactionId.Value));

            var unauthorizedUpdate = await UpdateByIdAsUserBAsync(
                rlsHttpClient, settings, userB.AccessToken, transactionId.Value, marker);
            Assert.Empty(unauthorizedUpdate);

            var stillOwnedByA = await transactionService.GetAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None);
            Assert.NotNull(stillOwnedByA);
            Assert.Equal(marker, stillOwnedByA.Notes);

            var unauthorizedDelete = await DeleteByIdAsUserBAsync(
                rlsHttpClient, settings, userB.AccessToken, transactionId.Value);
            Assert.Empty(unauthorizedDelete);

            var afterOtherUserDelete = await transactionService.GetAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None);
            Assert.NotNull(afterOtherUserDelete);

            transaction.Amount = 56.78m;
            transaction.Category = "Updated by owner";
            Assert.True(await transactionService.UpdateAsync(
                transaction, userA.UserId, userA.AccessToken, CancellationToken.None));

            var updated = await transactionService.GetAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None);
            Assert.NotNull(updated);
            Assert.Equal(56.78m, updated.Amount);
            Assert.Equal("Updated by owner", updated.Category);

            Assert.True(await transactionService.DeleteAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None));
            Assert.Null(await transactionService.GetAsync(
                transactionId.Value, userA.UserId, userA.AccessToken, CancellationToken.None));
        }
        finally
        {
            if (cleanupArmed)
                await CleanupAsync(transactionService, userA, marker, transactionId);
        }
    }

    private static async Task<SupabaseSession> SignInAsync(
        SupabaseAuthService authService, string email, string password)
    {
        var session = await authService.SignInAsync(new LoginInput { Email = email, Password = password }, CancellationToken.None);
        return session ?? throw new InvalidOperationException("Staging test user sign-in returned no session. Ensure both dedicated staging users are confirmed.");
    }

    private static async Task VerifyStagingGuardAsync(
        HttpClient client, StagingSupabaseSettings settings)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{settings.Url.TrimEnd('/')}/rest/v1/staging_test_guard?select=project_ref,enabled&guard_key=eq.staging-ci");
        request.Headers.Add("apikey", settings.AnonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AnonKey);
        using var response = await client.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Staging target guard returned HTTP {(int)response.StatusCode}; verify the dedicated staging marker. No sign-in or transaction request was sent.");

        List<StagingGuardRow>? rows;
        try
        {
            rows = await response.Content.ReadFromJsonAsync<List<StagingGuardRow>>();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Staging target guard returned an unreadable response.");
        }

        if (rows is not [{ Enabled: true } guard] || rows.Count != 1
            || !string.Equals(guard.ProjectRef, settings.ProjectRef, StringComparison.Ordinal))
            throw new InvalidOperationException("Staging target guard is missing, disabled, or does not match STAGING_SUPABASE_PROJECT_REF. No sign-in or transaction request was sent.");
    }

    private static async Task CleanupAsync(
        SupabaseTransactionService service, SupabaseSession owner, string marker, long? knownId)
    {
        if (knownId.HasValue)
        {
            await service.DeleteAsync(knownId.Value, owner.UserId, owner.AccessToken, CancellationToken.None);
            if (await service.GetAsync(knownId.Value, owner.UserId, owner.AccessToken, CancellationToken.None) is not null)
                throw new InvalidOperationException("Could not verify removal of the staging test transaction.");
            return;
        }

        var ownerRows = await service.GetAllAsync(owner.UserId, owner.AccessToken, CancellationToken.None);
        foreach (var row in ownerRows.Where(row => row.Notes == marker && row.Id.HasValue))
            await service.DeleteAsync(row.Id!.Value, owner.UserId, owner.AccessToken, CancellationToken.None);

        var remaining = await service.GetAllAsync(owner.UserId, owner.AccessToken, CancellationToken.None);
        if (remaining.Any(row => row.Notes == marker))
            throw new InvalidOperationException("Could not verify cleanup of the uniquely tagged staging test transaction.");
    }

    private static async Task<IReadOnlyList<JsonElement>> ReadRowsByIdAsync(
        HttpClient client, StagingSupabaseSettings settings, string accessToken, long id)
    {
        using var response = await SendRlsRequestAsync(
            client, settings, accessToken, HttpMethod.Get, $"?select=id&id=eq.{id}");
        EnsureOk(response);
        return await ReadRowsAsync(response);
    }

    private static async Task<IReadOnlyList<JsonElement>> UpdateByIdAsUserBAsync(
        HttpClient client, StagingSupabaseSettings settings, string accessToken, long id, string marker)
    {
        using var request = CreateRlsRequest(
            settings, accessToken, HttpMethod.Patch, $"?id=eq.{id}&select=id");
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        request.Content = JsonContent.Create(new { notes = $"{marker}:modified-by-user-b" });
        using var response = await client.SendAsync(request);
        EnsureOk(response);
        return await ReadRowsAsync(response);
    }

    private static async Task<IReadOnlyList<JsonElement>> DeleteByIdAsUserBAsync(
        HttpClient client, StagingSupabaseSettings settings, string accessToken, long id)
    {
        using var request = CreateRlsRequest(
            settings, accessToken, HttpMethod.Delete, $"?id=eq.{id}&select=id");
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        using var response = await client.SendAsync(request);
        EnsureOk(response);
        return await ReadRowsAsync(response);
    }

    private static async Task<HttpResponseMessage> SendRlsRequestAsync(
        HttpClient client,
        StagingSupabaseSettings settings,
        string accessToken,
        HttpMethod method,
        string query)
    {
        using var request = CreateRlsRequest(settings, accessToken, method, query);
        return await client.SendAsync(request);
    }

    private static HttpRequestMessage CreateRlsRequest(
        StagingSupabaseSettings settings, string accessToken, HttpMethod method, string query)
    {
        var request = new HttpRequestMessage(
            method,
            $"{settings.Url.TrimEnd('/')}/rest/v1/transactions{query}");
        request.Headers.Add("apikey", settings.AnonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static void EnsureOk(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Staging RLS probe returned HTTP {(int)response.StatusCode}; verify staging table grants and RLS policies.");
    }

    private static async Task<IReadOnlyList<JsonElement>> ReadRowsAsync(HttpResponseMessage response)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Staging RLS probe returned an unexpected response shape.");
            return document.RootElement.EnumerateArray().Select(row => row.Clone()).ToArray();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Staging RLS probe returned an unreadable response.");
        }
    }

    private sealed class StagingGuardRow
    {
        [JsonPropertyName("project_ref")]
        public string ProjectRef { get; init; } = "";

        [JsonPropertyName("enabled")]
        public bool Enabled { get; init; }
    }
}
