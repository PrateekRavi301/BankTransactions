using System.Security.Claims;
using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BankTransactions.Controllers;

public sealed class TransactionsController(
    TransactionFileService fileService,
    SupabaseTransactionService transactionService,
    SupabaseAuthService authService,
    ILogger<TransactionsController> logger) : Controller
{
    [HttpGet]
    public IActionResult Index() => RedirectToAction(nameof(Offline));

    [HttpGet]
    public IActionResult Offline() => View();

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(10_500_000)]
    public async Task<IActionResult> Import(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "Choose a non-empty .xlsx or .json file." });
        if (file.Length > 10 * 1024 * 1024)
            return BadRequest(new { message = "Files must be 10 MB or smaller." });

        await using var stream = file.OpenReadStream();
        var result = Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".json" => fileService.ImportJson(stream),
            ".xlsx" => fileService.ImportExcel(stream),
            _ => new ImportResult([], ["Choose a .xlsx Excel workbook or a .json transaction file."])
        };

        if (result.Errors.Count > 0)
            return BadRequest(new { message = "The file was not imported. Correct the listed issues and try again.", errors = result.Errors });

        return Ok(new { transactions = result.Transactions, count = result.Transactions.Count });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(5_000_000)]
    public IActionResult Export([FromBody] List<TransactionRecord>? transactions)
    {
        if (transactions is null)
            return BadRequest(new { message = "A transaction list is required." });
        if (transactions.Count > TransactionFileService.MaximumTransactions)
            return BadRequest(new { message = $"A file can contain at most {TransactionFileService.MaximumTransactions:N0} transactions." });
        if (transactions.Any(transaction => transaction is null))
            return BadRequest(new { message = "Every transaction must be an object." });

        var errors = transactions.SelectMany((record, index) =>
            TransactionFileService.ValidateRecord(record).Select(error => $"Transaction {index + 1}: {error}")).ToArray();
        if (errors.Length > 0)
            return BadRequest(new { message = "One or more transactions are invalid.", errors });

        var bytes = fileService.ExportExcel(transactions);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"transactions-{DateTime.UtcNow:yyyy-MM-dd}.xlsx");
    }

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Online(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        try
        {
            var accessToken = await authService.GetValidAccessTokenAsync(User, HttpContext, cancellationToken);
            if (accessToken is null)
                return RedirectToAction("Index", "Auth");

            var records = await transactionService.GetAllAsync(userId, accessToken, cancellationToken);
            return View(records);
        }
        catch (SupabaseApiException exception)
        {
            logger.LogWarning("Supabase transaction read failed: {Reason}", exception.UserMessage);
            TempData["Error"] = exception.UserMessage;
            return View(Array.Empty<TransactionRecord>());
        }
        catch (HttpRequestException)
        {
            TempData["Error"] = "Could not reach Supabase. Check your connection and try again.";
            return View(Array.Empty<TransactionRecord>());
        }
    }

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Edit(long? id, CancellationToken cancellationToken)
    {
        var transaction = new TransactionRecord { Date = DateOnly.FromDateTime(DateTime.Today) };
        if (id.HasValue)
        {
            try
            {
                var accessToken = await authService.GetValidAccessTokenAsync(User, HttpContext, cancellationToken);
                if (accessToken is null)
                    return RedirectToAction("Index", "Auth");

                transaction = await transactionService.GetAsync(
                    id.Value, User.FindFirstValue(ClaimTypes.NameIdentifier)!, accessToken, cancellationToken)
                    ?? throw new InvalidOperationException("Transaction not found.");
            }
            catch (InvalidOperationException)
            {
                return NotFound();
            }
            catch (SupabaseApiException exception)
            {
                TempData["Error"] = exception.UserMessage;
                return RedirectToAction(nameof(Online));
            }
            catch (HttpRequestException)
            {
                TempData["Error"] = "Could not reach Supabase. Check your connection and try again.";
                return RedirectToAction(nameof(Online));
            }
        }

        return View(transaction);
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(TransactionRecord transaction, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View("Edit", transaction);

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        try
        {
            var accessToken = await authService.GetValidAccessTokenAsync(User, HttpContext, cancellationToken);
            if (accessToken is null)
                return RedirectToAction("Index", "Auth");

            if (transaction.Id.HasValue)
            {
                if (!await transactionService.UpdateAsync(transaction, userId, accessToken, cancellationToken))
                    return NotFound();
            }
            else
            {
                await transactionService.CreateAsync(transaction, userId, accessToken, cancellationToken);
            }

            TempData["Notice"] = "Transaction saved.";
            return RedirectToAction(nameof(Online));
        }
        catch (SupabaseApiException exception)
        {
            logger.LogWarning("Supabase transaction save failed: {Reason}", exception.UserMessage);
            ModelState.AddModelError(string.Empty, exception.UserMessage);
            return View("Edit", transaction);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "Could not reach Supabase. Check your connection and try again.");
            return View("Edit", transaction);
        }
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        try
        {
            var accessToken = await authService.GetValidAccessTokenAsync(User, HttpContext, cancellationToken);
            if (accessToken is null)
                return RedirectToAction("Index", "Auth");

            if (!await transactionService.DeleteAsync(
                id, User.FindFirstValue(ClaimTypes.NameIdentifier)!, accessToken, cancellationToken))
                return NotFound();

            TempData["Notice"] = "Transaction deleted.";
        }
        catch (SupabaseApiException exception)
        {
            TempData["Error"] = exception.UserMessage;
        }
        catch (HttpRequestException)
        {
            TempData["Error"] = "Could not reach Supabase. Check your connection and try again.";
        }

        return RedirectToAction(nameof(Online));
    }
}
