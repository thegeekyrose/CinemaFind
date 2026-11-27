using CinemaFind.Algorithms;
using CinemaFind.Models;
using CinemaFind.Models.ViewModels;
using CinemaFind.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace CinemaFind.Controllers
{
    [AllowAnonymous]
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly IRecommendationService _recommendations;
        private readonly UserManager<ApplicationUser> _userManager;

        public HomeController(
            ILogger<HomeController> logger,
            IRecommendationService recommendations,
            UserManager<ApplicationUser> userManager)
        {
            _logger = logger;
            _recommendations = recommendations;
            _userManager = userManager;
        }

        public async Task<IActionResult> Index()
        {
            var snapshot = await _recommendations.GetSnapshotAsync();

            var model = new HomeViewModel
            {
                FilmCount = snapshot.Cards.Count,
                UserCount = snapshot.UserCount,
                RatingCount = snapshot.RatingCount
            };

            var topRated = snapshot.CardList
                .Where(c => c.RatingCount >= 3 && c.AverageRating.HasValue)
                .ToList();

            QuickSort.Sort(topRated, (a, b) =>
            {
                int byRating = b.AverageRating!.Value.CompareTo(a.AverageRating!.Value);

                return byRating != 0
                    ? byRating
                    : string.Compare(a.Film.Title, b.Film.Title, StringComparison.OrdinalIgnoreCase);
            });

            model.TopRated = topRated.Take(14).ToList();

            var newest = snapshot.CardList.ToList();

            QuickSort.Sort(newest, (a, b) =>
            {
                int byDate = Nullable.Compare(b.Film.ReleaseDate, a.Film.ReleaseDate);

                return byDate != 0
                    ? byDate
                    : string.Compare(a.Film.Title, b.Film.Title, StringComparison.OrdinalIgnoreCase);
            });

            model.Newest = newest.Take(14).ToList();

            var featuredPool = model.TopRated
                .Where(c => !string.IsNullOrWhiteSpace(c.Film.PosterUrl))
                .Take(5)
                .ToList();

            model.Featured = featuredPool.Count > 0
                ? featuredPool[DateTime.UtcNow.DayOfYear % featuredPool.Count]
                : model.TopRated.FirstOrDefault() ?? snapshot.CardList.FirstOrDefault();

            model.Genres = snapshot.Genres
                .Select(g => new GenreTileViewModel
                {
                    Id = g.Id,
                    Name = g.Name,
                    Count = snapshot.CardList.Count(c => c.Film.FilmGenres.Any(fg => fg.GenreId == g.Id))
                })
                .Where(g => g.Count > 0)
                .ToList();

            var userId = _userManager.GetUserId(User);

            if (userId != null)
            {
                var recommended = await _recommendations.GetForUserAsync(userId, 14);

                model.Recommended = recommended.Items.Select(i => i.Card).ToList();
                model.RecommendedIsColdStart = recommended.IsColdStart;
            }

            return View(model);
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
