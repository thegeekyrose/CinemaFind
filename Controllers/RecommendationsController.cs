using CinemaFind.Models;
using CinemaFind.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CinemaFind.Controllers
{
    [Authorize]
    public class RecommendationsController : Controller
    {
        private readonly IRecommendationService _recommendations;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _environment;

        public RecommendationsController(
            IRecommendationService recommendations,
            UserManager<ApplicationUser> userManager,
            IWebHostEnvironment environment)
        {
            _recommendations = recommendations;
            _userManager = userManager;
            _environment = environment;
        }

        // GET: /Recommendations
        public async Task<IActionResult> Index()
        {
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
            {
                return Challenge();
            }

            var model = await _recommendations.GetForUserAsync(user.Id, 18);
            model.DisplayName = user.DisplayName ?? user.UserName ?? "you";

            return View(model);
        }

        // GET: /Recommendations/Insights
        // Technical diagnostics page: available only while developing (not linked in the UI).
        public async Task<IActionResult> Insights()
        {
            if (!_environment.IsDevelopment())
            {
                return NotFound();
            }

            var userId = _userManager.GetUserId(User);

            if (userId == null)
            {
                return Challenge();
            }

            var model = await _recommendations.GetInsightsAsync(userId);

            return View(model);
        }
    }
}
