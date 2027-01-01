using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BankTransactions.Controllers;

[AllowAnonymous]
public sealed class AuthController(SupabaseAuthService authService, ILogger<AuthController> logger) : Controller
{
    [HttpGet]
    public IActionResult Index() => View(new AuthPageViewModel
    {
        SupabaseConfigured = authService.IsConfigured,
        Notice = TempData["Notice"] as string,
        Error = TempData["Error"] as string
    });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View("Index", new AuthPageViewModel { SupabaseConfigured = authService.IsConfigured });

        try
        {
            var session = await authService.SignInAsync(input, cancellationToken);
            if (session is null)
            {
                TempData["Notice"] = "Check your email for a confirmation link, then sign in.";
                return RedirectToAction(nameof(Index));
            }

            await authService.SignInCookieAsync(HttpContext, session);
            return RedirectToAction("Online", "Transactions");
        }
        catch (SupabaseAuthException exception)
        {
            logger.LogWarning("Supabase sign-in failed: {Reason}", exception.UserMessage);
            return View("Index", new AuthPageViewModel
            {
                SupabaseConfigured = authService.IsConfigured,
                Error = exception.UserMessage
            });
        }
        catch (HttpRequestException)
        {
            return View("Index", new AuthPageViewModel
            {
                SupabaseConfigured = authService.IsConfigured,
                Error = "Could not reach Supabase. Check your connection and try again."
            });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View("Index", new AuthPageViewModel { SupabaseConfigured = authService.IsConfigured });

        try
        {
            var session = await authService.SignUpAsync(input, cancellationToken);
            if (session is null)
            {
                TempData["Notice"] = "If this email can be registered, check your inbox for a confirmation link. If you already have an account, sign in.";
                return RedirectToAction(nameof(Index));
            }

            await authService.SignInCookieAsync(HttpContext, session);
            return RedirectToAction("Online", "Transactions");
        }
        catch (SupabaseAuthException exception)
        {
            logger.LogWarning("Supabase registration failed: {Reason}", exception.UserMessage);
            return View("Index", new AuthPageViewModel
            {
                SupabaseConfigured = authService.IsConfigured,
                Error = exception.UserMessage
            });
        }
        catch (HttpRequestException)
        {
            return View("Index", new AuthPageViewModel
            {
                SupabaseConfigured = authService.IsConfigured,
                Error = "Could not reach Supabase. Check your connection and try again."
            });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction("Index", "Home");
    }
}
