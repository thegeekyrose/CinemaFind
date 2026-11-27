using CinemaFind.Algorithms;
using CinemaFind.Data;
using CinemaFind.Models;
using CinemaFind.Models.ViewModels;
using CinemaFind.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace CinemaFind.Controllers
{
    [AllowAnonymous]
    public class MoviesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IRecommendationService _recommendations;

        public MoviesController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IRecommendationService recommendations)
        {
            _context = context;
            _userManager = userManager;
            _recommendations = recommendations;
        }

        // GET: /Movies
        public async Task<IActionResult> Index(
            [FromQuery] MovieIndexViewModel model)
        {
            int currentYear = DateTime.Today.Year;

            // Additional validation: do not allow future release years.
            if (model.FromYear.HasValue &&
                model.FromYear.Value > currentYear)
            {
                ModelState.AddModelError(
                    nameof(model.FromYear),
                    $"The year cannot be greater than {currentYear}.");
            }

            if (model.ToYear.HasValue &&
                model.ToYear.Value > currentYear)
            {
                ModelState.AddModelError(
                    nameof(model.ToYear),
                    $"The year cannot be greater than {currentYear}.");
            }

            // Validate the relationship between the two boundaries.
            if (model.FromYear.HasValue &&
                model.ToYear.HasValue &&
                model.FromYear.Value > model.ToYear.Value)
            {
                ModelState.AddModelError(
                    nameof(model.ToYear),
                    "The ending year must be greater than or equal to the starting year.");
            }

            bool validYearFilters =
                ModelState.GetFieldValidationState(nameof(model.FromYear)) != ModelValidationState.Invalid &&
                ModelState.GetFieldValidationState(nameof(model.ToYear)) != ModelValidationState.Invalid;

            bool validOtherFilters =
                ModelState.GetFieldValidationState(nameof(model.MinRating)) != ModelValidationState.Invalid &&
                ModelState.GetFieldValidationState(nameof(model.MaxRuntime)) != ModelValidationState.Invalid;

            var snapshot = await _recommendations.GetSnapshotAsync();
            var all = snapshot.CardList;

            // ---------- 1. LINEAR SEARCH over title, synopsis, director and cast ----------
            var timer = Stopwatch.StartNew();

            IReadOnlyList<MovieCardViewModel> candidates = all;
            int comparisons = all.Count;

            if (!string.IsNullOrWhiteSpace(model.SearchQuery))
            {
                var terms = model.SearchQuery
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                var search = LinearSearch.Search(all, card => MatchesAllTerms(card, terms));

                candidates = search.Matches;
                comparisons = search.Comparisons;
            }

            // ---------- 2. FILTERING by several criteria (also a linear scan) ----------
            var selectedGenres = new HashSet<int>(model.SelectedGenreIds);

            var filtered = LinearSearch.Search(candidates, card =>
                PassesFilters(card, model, selectedGenres, validYearFilters, validOtherFilters));

            var results = filtered.Matches;
            comparisons += filtered.Comparisons;

            timer.Stop();
            double searchMs = timer.Elapsed.TotalMilliseconds;

            // ---------- 3. QUICK SORT ----------
            timer.Restart();
            QuickSort.Sort(results, GetComparison(model.SortOrder));
            timer.Stop();

            model.Movies = results;
            model.TotalFilms = all.Count;
            model.SearchComparisons = comparisons;
            model.SearchMilliseconds = searchMs;
            model.SortMilliseconds = timer.Elapsed.TotalMilliseconds;

            model.Genres = snapshot.Genres
                .Select(g => new SelectListItem
                {
                    Value = g.Id.ToString(),
                    Text = g.Name
                })
                .ToList();

            return View(model);
        }

        // GET: /Movies/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var film = await _context.Films
                .Include(f => f.FilmGenres)
                    .ThenInclude(fg => fg.Genre)
                .Include(f => f.FilmPeople)
                    .ThenInclude(fp => fp.Person)
                .FirstOrDefaultAsync(f => f.Id == id);

            if (film == null)
            {
                return NotFound();
            }

            // Get overall movie rating statistics.
            var ratingsQuery = _context.UserRatings
                .Where(r => r.FilmId == film.Id);

            int ratingCount = await ratingsQuery.CountAsync();

            double? averageRating = ratingCount > 0
                ? await ratingsQuery.AverageAsync(r => (double)r.Score)
                : null;

            // Prepare user-specific information.
            int? userRating = null;
            int? viewingProgress = null;
            bool hasViewingHistory = false;
            RecommendedFilmViewModel? match = null;

            var userId = _userManager.GetUserId(User);

            if (userId != null)
            {
                userRating = await _context.UserRatings
                    .Where(r =>
                        r.UserId == userId &&
                        r.FilmId == film.Id)
                    .Select(r => (int?)r.Score)
                    .FirstOrDefaultAsync();

                var history = await _context.ViewingHistories
                    .FirstOrDefaultAsync(h =>
                        h.UserId == userId &&
                        h.FilmId == film.Id);

                if (history != null)
                {
                    hasViewingHistory = true;
                    viewingProgress = history.Progress;
                }

                // Personal match (null when the user has already seen the film).
                match = await _recommendations.GetMatchAsync(userId, film.Id);
            }

            var directors = film.FilmPeople
                .Where(p => p.Role == "Director")
                .Select(p => p.Person.Name)
                .ToList();

            var cast = film.FilmPeople
                .Where(p => p.Role == "Actor")
                .OrderBy(p => p.CastOrder ?? int.MaxValue)
                .Select(p => p.Person.Name)
                .ToList();

            var viewModel = new MovieDetailsViewModel
            {
                Film = film,
                AverageRating = averageRating,
                RatingCount = ratingCount,
                UserRating = userRating,
                ViewingProgress = viewingProgress,
                HasViewingHistory = hasViewingHistory,
                Director = directors.Count > 0 ? string.Join(", ", directors) : null,
                Cast = cast,
                Match = match,
                AlsoWatched = await _recommendations.GetAlsoWatchedAsync(film.Id, 8)
            };

            return View(viewModel);
        }

        // ------------------------------------------------------------------ helpers
        private static bool MatchesAllTerms(MovieCardViewModel card, string[] terms)
        {
            // Every search word must appear in the title, synopsis, director or cast.
            foreach (var term in terms)
            {
                bool found =
                    LinearSearch.ContainsIgnoreCase(card.Film.Title, term) ||
                    LinearSearch.ContainsIgnoreCase(card.Film.Synopsis, term) ||
                    LinearSearch.ContainsIgnoreCase(card.Director, term) ||
                    card.Cast.Any(name => LinearSearch.ContainsIgnoreCase(name, term));

                if (!found)
                    return false;
            }

            return true;
        }

        private static bool PassesFilters(
            MovieCardViewModel card,
            MovieIndexViewModel model,
            HashSet<int> selectedGenres,
            bool validYearFilters,
            bool validOtherFilters)
        {
            var film = card.Film;

            // Genre: the film must have at least one of the selected genres.
            if (selectedGenres.Count > 0 &&
                !film.FilmGenres.Any(fg => selectedGenres.Contains(fg.GenreId)))
            {
                return false;
            }

            if (validYearFilters)
            {
                if (model.FromYear.HasValue &&
                    (!film.ReleaseDate.HasValue || film.ReleaseDate.Value.Year < model.FromYear.Value))
                {
                    return false;
                }

                if (model.ToYear.HasValue &&
                    (!film.ReleaseDate.HasValue || film.ReleaseDate.Value.Year > model.ToYear.Value))
                {
                    return false;
                }
            }

            if (validOtherFilters)
            {
                if (model.MinRating.HasValue && model.MinRating.Value > 0 &&
                    (!card.AverageRating.HasValue || card.AverageRating.Value < model.MinRating.Value))
                {
                    return false;
                }

                if (model.MaxRuntime.HasValue &&
                    (!film.RuntimeMinutes.HasValue || film.RuntimeMinutes.Value > model.MaxRuntime.Value))
                {
                    return false;
                }
            }

            return true;
        }

        private static int ByTitle(MovieCardViewModel a, MovieCardViewModel b)
        {
            return string.Compare(a.Film.Title, b.Film.Title, StringComparison.OrdinalIgnoreCase);
        }

        private static Comparison<MovieCardViewModel> GetComparison(string? sortOrder)
        {
            switch (sortOrder)
            {
                case "title_desc":
                    return (a, b) => ByTitle(b, a);

                case "year":
                    return (a, b) =>
                    {
                        int c = Nullable.Compare(a.Film.ReleaseDate, b.Film.ReleaseDate);
                        return c != 0 ? c : ByTitle(a, b);
                    };

                case "year_desc":
                    return (a, b) =>
                    {
                        int c = Nullable.Compare(b.Film.ReleaseDate, a.Film.ReleaseDate);
                        return c != 0 ? c : ByTitle(a, b);
                    };

                case "rating":
                    return (a, b) =>
                    {
                        int c = (b.AverageRating ?? -1).CompareTo(a.AverageRating ?? -1);
                        return c != 0 ? c : ByTitle(a, b);
                    };

                case "runtime":
                    return (a, b) =>
                    {
                        int c = (a.Film.RuntimeMinutes ?? int.MaxValue)
                            .CompareTo(b.Film.RuntimeMinutes ?? int.MaxValue);
                        return c != 0 ? c : ByTitle(a, b);
                    };

                case "popular":
                    return (a, b) =>
                    {
                        int c = b.ViewCount.CompareTo(a.ViewCount);
                        return c != 0 ? c : ByTitle(a, b);
                    };

                default:
                    return ByTitle;
            }
        }
    }
}
