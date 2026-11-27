
using CinemaFind.Data;
using CinemaFind.Models;
using CinemaFind.Models.ViewModels;
using CinemaFind.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaFind.Controllers
{
    [AllowAnonymous]
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ApplicationDbContext _context;
        private readonly IRecommendationService _recommendations;

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ApplicationDbContext context,
            IRecommendationService recommendations)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _context = context;
            _recommendations = recommendations;
        }

        // GET: /Account/Register
        [HttpGet]
        public IActionResult Register()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Movies");
            }

            return View();
        }

        // POST: /Account/Register
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(
            RegisterViewModel model)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Movies");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = new ApplicationUser
            {
                DisplayName = model.DisplayName.Trim(),
                UserName = model.Email.Trim(),
                Email = model.Email.Trim()
            };

            var result = await _userManager.CreateAsync(
                user,
                model.Password);

            if (result.Succeeded)
            {
                // Sign in the newly registered user.
                await _signInManager.SignInAsync(
                    user,
                    isPersistent: false);

                return RedirectToAction("Index", "Movies");
            }

            // Display Identity validation errors.
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(
                    string.Empty,
                    error.Description);
            }

            return View(model);
        }

        // GET: /Account/Login
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Movies");
            }

            ViewData["ReturnUrl"] = returnUrl;

            return View();
        }

        // POST: /Account/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(
            LoginViewModel model,
            string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Movies");
            }

            ViewData["ReturnUrl"] = returnUrl;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var result = await _signInManager.PasswordSignInAsync(
                model.Email.Trim(),
                model.Password,
                model.RememberMe,
                lockoutOnFailure: true);

            if (result.Succeeded)
            {
                if (!string.IsNullOrEmpty(returnUrl) &&
                    Url.IsLocalUrl(returnUrl))
                {
                    return LocalRedirect(returnUrl);
                }

                return RedirectToAction("Index", "Movies");
            }

            if (result.IsLockedOut)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "This account is temporarily locked due to multiple failed login attempts.");
            }
            else
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Invalid email or password.");
            }

            return View(model);
        }

        // POST: /Account/Logout
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();

            return RedirectToAction("Index", "Movies");
        }

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Profile()
        {
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
            {
                await _signInManager.SignOutAsync();
                return Challenge();
            }

            var model = new AccountProfileViewModel
            {
                DisplayName = user.DisplayName ?? user.UserName ?? "User",
                Email = user.Email ?? string.Empty,
                ProfilePictureUrl = user.ProfilePictureUrl,
                Taste = await _recommendations.GetTasteProfileAsync(user.Id)
            };

            // Latest viewing history, together with the user's own rating.
            var history = await _context.ViewingHistories
                .AsNoTracking()
                .Where(h => h.UserId == user.Id)
                .Include(h => h.Film)
                    .ThenInclude(f => f.FilmGenres)
                        .ThenInclude(fg => fg.Genre)
                .OrderByDescending(h => h.ViewedAt)
                .Take(20)
                .ToListAsync();

            var filmIds = history.Select(h => h.FilmId).ToList();

            var scores = await _context.UserRatings
                .AsNoTracking()
                .Where(r => r.UserId == user.Id && filmIds.Contains(r.FilmId))
                .ToDictionaryAsync(r => r.FilmId, r => r.Score);

            model.History = history
                .Select(h => new HistoryItemViewModel
                {
                    Film = h.Film,
                    ViewedAt = h.ViewedAt,
                    Progress = h.Progress ?? 0,
                    Completed = h.Completed,
                    Score = scores.TryGetValue(h.FilmId, out int score) ? score : (int?)null
                })
                .ToList();

            return View(model);
        }

    }
}
