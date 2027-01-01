using BankTransactions.Models;
using BankTransactions.Services;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace BankTransactions.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;

        private readonly SupabaseAuthService _authService;

        public HomeController(ILogger<HomeController> logger, SupabaseAuthService authService)
        {
            _logger = logger;
            _authService = authService;
        }

        public IActionResult Index()
        {
            ViewBag.SupabaseConfigured = _authService.IsConfigured;
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
