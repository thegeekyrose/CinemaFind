using System.Globalization;
using CinemaFind.Data;
using CinemaFind.Models;
using CinemaFind.Models.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CinemaFind.Services
{
    /// <summary>
    /// Everything the pages need, loaded once and cached for a short time:
    /// film cards with aggregated statistics, genres, and the fitted
    /// recommendation engine (DBSCAN + Apriori + ID3).
    /// </summary>
    public sealed class CinemaSnapshot
    {
        public Dictionary<int, MovieCardViewModel> Cards { get; init; } = new();

        /// <summary>All cards ordered by film id.</summary>
        public List<MovieCardViewModel> CardList { get; init; } = new();

        public List<Genre> Genres { get; init; } = new();

        public RecommendationData Data { get; init; } = new();

        public RecommendationEngine Engine { get; init; } = null!;

        public Lazy<EvaluationResult> Evaluation { get; init; } = null!;

        public int UserCount { get; init; }

        public int RatingCount { get; init; }
    }

    public interface IRecommendationService
    {
        Task<CinemaSnapshot> GetSnapshotAsync();

        /// <summary>Call after ratings / viewing history change so the model is rebuilt.</summary>
        void Invalidate();

        Task<RecommendationsViewModel> GetForUserAsync(string userId, int count = 12);

        Task<RecommendedFilmViewModel?> GetMatchAsync(string userId, int filmId);

        Task<TasteProfileViewModel> GetTasteProfileAsync(string userId);

        Task<List<MovieCardViewModel>> GetAlsoWatchedAsync(int filmId, int count = 8);

        Task<InsightsViewModel> GetInsightsAsync(string userId);
    }

    public sealed class RecommendationService : IRecommendationService
    {
        private const string CacheKey = "cinemafind-snapshot";

        private static readonly RecommendationSettings Settings = new();

        private readonly ApplicationDbContext _context;
        private readonly IMemoryCache _cache;

        public RecommendationService(ApplicationDbContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // ======================================================== snapshot
        public async Task<CinemaSnapshot> GetSnapshotAsync()
        {
            if (_cache.TryGetValue(CacheKey, out CinemaSnapshot? cached) && cached != null)
                return cached;

            var snapshot = await LoadSnapshotAsync();

            _cache.Set(CacheKey, snapshot, TimeSpan.FromMinutes(2));

            return snapshot;
        }

        public void Invalidate()
        {
            _cache.Remove(CacheKey);
        }

        private async Task<CinemaSnapshot> LoadSnapshotAsync()
        {
            var films = await _context.Films
                .AsNoTracking()
                .Include(f => f.FilmGenres).ThenInclude(fg => fg.Genre)
                .Include(f => f.FilmPeople).ThenInclude(fp => fp.Person)
                .AsSplitQuery()
                .OrderBy(f => f.Id)
                .ToListAsync();

            var genres = await _context.Genres
                .AsNoTracking()
                .OrderBy(g => g.Name)
                .ToListAsync();

            var ratings = await _context.UserRatings
                .AsNoTracking()
                .Select(r => new { r.UserId, r.FilmId, r.Score })
                .ToListAsync();

            var views = await _context.ViewingHistories
                .AsNoTracking()
                .Select(h => new { h.UserId, h.FilmId, h.Completed })
                .ToListAsync();

            // ---- raw data for the algorithms --------------------------
            var data = new RecommendationData();

            foreach (var film in films)
            {
                data.Films[film.Id] = new EngineFilm
                {
                    Id = film.Id,
                    Title = film.Title,
                    Year = film.ReleaseDate?.Year ?? 2000,
                    Runtime = film.RuntimeMinutes ?? 110,
                    Genres = film.FilmGenres
                        .Select(fg => fg.Genre.Name)
                        .OrderBy(n => n, StringComparer.Ordinal)
                        .ToList()
                };
            }

            foreach (var r in ratings)
            {
                if (!data.Films.ContainsKey(r.FilmId))
                    continue;

                if (!data.Ratings.TryGetValue(r.UserId, out var userRatings))
                {
                    userRatings = new Dictionary<int, int>();
                    data.Ratings[r.UserId] = userRatings;
                }

                userRatings[r.FilmId] = r.Score;
            }

            foreach (var v in views)
            {
                if (!data.Films.ContainsKey(v.FilmId))
                    continue;

                if (!data.Viewed.TryGetValue(v.UserId, out var viewed))
                {
                    viewed = new HashSet<int>();
                    data.Viewed[v.UserId] = viewed;
                }

                viewed.Add(v.FilmId);

                if (v.Completed)
                {
                    if (!data.Completed.TryGetValue(v.UserId, out var completed))
                    {
                        completed = new HashSet<int>();
                        data.Completed[v.UserId] = completed;
                    }

                    completed.Add(v.FilmId);
                }
            }

            // ---- per-film statistics ---------------------------------
            var average = new Dictionary<int, double>();
            var ratingCount = new Dictionary<int, int>();

            foreach (var group in ratings.GroupBy(r => r.FilmId))
            {
                average[group.Key] = group.Average(x => (double)x.Score);
                ratingCount[group.Key] = group.Count();
            }

            var viewCount = new Dictionary<int, int>();

            foreach (var group in views.GroupBy(v => v.FilmId))
                viewCount[group.Key] = group.Count();

            // ---- cards -------------------------------------------------
            var cards = new Dictionary<int, MovieCardViewModel>();
            var cardList = new List<MovieCardViewModel>();

            foreach (var film in films)
            {
                var directors = film.FilmPeople
                    .Where(p => p.Role == "Director")
                    .Select(p => p.Person.Name)
                    .ToList();

                var cast = film.FilmPeople
                    .Where(p => p.Role == "Actor")
                    .OrderBy(p => p.CastOrder ?? int.MaxValue)
                    .Select(p => p.Person.Name)
                    .ToList();

                var card = new MovieCardViewModel
                {
                    Film = film,
                    AverageRating = average.TryGetValue(film.Id, out double avg) ? avg : (double?)null,
                    RatingCount = ratingCount.TryGetValue(film.Id, out int rc) ? rc : 0,
                    ViewCount = viewCount.TryGetValue(film.Id, out int vc) ? vc : 0,
                    Director = directors.Count > 0 ? string.Join(", ", directors) : null,
                    Cast = cast
                };

                cards[film.Id] = card;
                cardList.Add(card);
            }

            var engine = new RecommendationEngine(data, Settings);

            return new CinemaSnapshot
            {
                Cards = cards,
                CardList = cardList,
                Genres = genres,
                Data = data,
                Engine = engine,
                Evaluation = new Lazy<EvaluationResult>(
                    () => RecommendationEvaluator.Run(data, Settings)),
                UserCount = data.UserIds().Count,
                RatingCount = ratings.Count
            };
        }

        // ================================================== recommendations
        public async Task<RecommendationsViewModel> GetForUserAsync(string userId, int count = 12)
        {
            var snapshot = await GetSnapshotAsync();
            var candidates = snapshot.Engine.Recommend(userId, count);

            var model = new RecommendationsViewModel
            {
                Taste = BuildTaste(snapshot, userId)
            };

            foreach (var candidate in candidates)
            {
                var item = BuildItem(snapshot, candidate);

                if (item != null)
                    model.Items.Add(item);
            }

            // Cold start = nothing personalised could be produced.
            model.IsColdStart = model.Items.Count == 0 || model.Items.All(i => i.IsPopularFallback);

            return model;
        }

        public async Task<RecommendedFilmViewModel?> GetMatchAsync(string userId, int filmId)
        {
            var snapshot = await GetSnapshotAsync();
            var candidate = snapshot.Engine.ScoreFilm(userId, filmId);

            return candidate == null ? null : BuildItem(snapshot, candidate);
        }

        public async Task<TasteProfileViewModel> GetTasteProfileAsync(string userId)
        {
            var snapshot = await GetSnapshotAsync();
            return BuildTaste(snapshot, userId);
        }

        private static TasteProfileViewModel BuildTaste(CinemaSnapshot snapshot, string userId)
        {
            var engine = snapshot.Engine;
            var ratings = snapshot.Data.RatingsOf(userId);

            var taste = new TasteProfileViewModel
            {
                RatingsCount = ratings.Count,
                WatchedCount = engine.SeenFilms(userId).Count,
                CompletedCount = snapshot.Data.CompletedOf(userId).Count,
                AverageGivenRating = ratings.Count > 0
                    ? ratings.Values.Average(v => (double)v)
                    : (double?)null,
                TopGenres = engine.UserTopGenres(userId, 3)
            };

            int cluster = engine.ClusterOf(userId);

            if (cluster >= 0)
            {
                taste.ClusterId = cluster;
                taste.ClusterSize = engine.ClusterSize(cluster);
                taste.ClusterGenres = engine.ClusterTopGenres(cluster, 3);
            }

            return taste;
        }

        private static RecommendedFilmViewModel? BuildItem(
            CinemaSnapshot snapshot,
            RecommendationCandidate candidate)
        {
            if (!snapshot.Cards.TryGetValue(candidate.FilmId, out var card))
                return null;

            int match = (int)Math.Round(Math.Clamp(candidate.Score, 0, 1) * 100);

            var reasons = new List<string>();
            string shortReason;

            if (candidate.Rule != null)
            {
                string watched = JoinTitles(snapshot, candidate.Rule.Antecedent);

                reasons.Add(
                    $"Viewers who watched {watched} often watch this too " +
                    $"({Percent(candidate.Rule.Confidence)}% of them did).");

                shortReason = candidate.Rule.Antecedent.Length == 1
                    ? $"Because you watched {TitleOf(snapshot, candidate.Rule.Antecedent[0])}"
                    : "Often watched together with your history";
            }
            else if (candidate.ClusterShare > 0)
            {
                shortReason = "Loved by viewers with your taste";
            }
            else
            {
                shortReason = "Popular with the community";
            }

            if (candidate.ClusterShare > 0)
            {
                reasons.Add(
                    $"{Percent(candidate.ClusterShare)}% of viewers with a taste similar to yours rated it 7 or higher.");
            }

            if (candidate.HasTree)
            {
                reasons.Add(
                    $"Based on your own ratings, we estimate a {Percent(candidate.Id3Probability)}% chance that you will like it.");
            }

            if (candidate.FromPopularity)
            {
                reasons.Add("Popular with the CinemaFind community.");
            }

            if (reasons.Count == 0)
            {
                reasons.Add("Popular with the CinemaFind community.");
            }

            return new RecommendedFilmViewModel
            {
                Card = card.WithMatch(match, shortReason),
                Score = candidate.Score,
                MatchPercent = match,
                Id3Probability = candidate.Id3Probability,
                AprioriConfidence = candidate.AprioriConfidence,
                ClusterShare = candidate.ClusterShare,
                HasTree = candidate.HasTree,
                IsPopularFallback = candidate.FromPopularity,
                ShortReason = shortReason,
                Reasons = reasons,
                DecisionPath = candidate.DecisionPath
                    .Select(step =>
                    {
                        int eq = step.IndexOf('=');
                        return eq < 0 ? step : DescribeCondition(step[..eq], step[(eq + 1)..]);
                    })
                    .ToList()
            };
        }

        // =================================================== also watched
        public async Task<List<MovieCardViewModel>> GetAlsoWatchedAsync(int filmId, int count = 8)
        {
            var snapshot = await GetSnapshotAsync();
            var result = new List<MovieCardViewModel>();

            if (!snapshot.Cards.TryGetValue(filmId, out var current))
                return result;

            var added = new HashSet<int> { filmId };

            // 1) Apriori rules  { this film } => { other film }
            var rules = snapshot.Engine.Rules
                .Where(r => r.Antecedent.Length == 1 && r.Antecedent[0] == filmId)
                .OrderByDescending(r => r.Confidence)
                .ThenByDescending(r => r.Lift);

            foreach (var rule in rules)
            {
                foreach (int other in rule.Consequent)
                {
                    if (result.Count >= count)
                        break;

                    if (!added.Add(other) || !snapshot.Cards.TryGetValue(other, out var card))
                        continue;

                    result.Add(card.WithMatch(
                        null,
                        $"Watched by {Percent(rule.Confidence)}% of this film's viewers"));
                }
            }

            // 2) Fallback: films with the most similar genres (Jaccard similarity).
            if (result.Count < count)
            {
                var genresOfCurrent = current.Film.FilmGenres
                    .Select(fg => fg.Genre.Name)
                    .ToHashSet();

                var similar = snapshot.CardList
                    .Where(c => !added.Contains(c.Film.Id))
                    .Select(c =>
                    {
                        var other = c.Film.FilmGenres.Select(fg => fg.Genre.Name).ToHashSet();
                        int intersection = other.Count(genresOfCurrent.Contains);
                        int union = genresOfCurrent.Count + other.Count - intersection;

                        return new { Card = c, Jaccard = union == 0 ? 0.0 : (double)intersection / union };
                    })
                    .Where(x => x.Jaccard > 0)
                    .OrderByDescending(x => x.Jaccard)
                    .ThenByDescending(x => x.Card.AverageRating ?? 0)
                    .ThenBy(x => x.Card.Film.Title, StringComparer.OrdinalIgnoreCase);

                foreach (var x in similar)
                {
                    if (result.Count >= count)
                        break;

                    result.Add(x.Card.WithMatch(null, "Similar genres"));
                }
            }

            return result;
        }

        // ============================================================ insights
        public async Task<InsightsViewModel> GetInsightsAsync(string userId)
        {
            var snapshot = await GetSnapshotAsync();
            var engine = snapshot.Engine;

            int userCluster = engine.ClusterOf(userId);

            var model = new InsightsViewModel
            {
                Settings = engine.Settings,
                TotalUsers = engine.TotalUserCount,
                ClusteredUsers = engine.ClusterableUserCount - engine.NoiseUserCount,
                NoiseUsers = engine.NoiseUserCount,
                FilmCount = snapshot.Cards.Count,
                RatingCount = snapshot.RatingCount,
                FrequentItemsetCount = engine.FrequentItemsetCount,
                RuleCount = engine.Rules.Count,
                UserRatingsCount = snapshot.Data.RatingsOf(userId).Count,
                Evaluation = snapshot.Evaluation.Value
            };

            foreach (int id in engine.ClusterIds())
            {
                model.Clusters.Add(new ClusterInfoViewModel
                {
                    Id = id,
                    Size = engine.ClusterSize(id),
                    TopGenres = engine.ClusterTopGenres(id, 3),
                    IsCurrentUserCluster = id == userCluster
                });
            }

            model.Clusters = model.Clusters
                .OrderByDescending(c => c.Size)
                .ToList();

            // Easiest rules to read: "film A => film B", strongest first.
            var displayRules = engine.Rules
                .Where(r => r.Antecedent.Length == 1 && r.Consequent.Length == 1)
                .OrderByDescending(r => r.Confidence * r.Lift)
                .Take(12)
                .ToList();

            if (displayRules.Count == 0)
                displayRules = engine.Rules.Take(12).ToList();

            foreach (var rule in displayRules)
            {
                model.TopRules.Add(new RuleViewModel
                {
                    Antecedent = rule.Antecedent.Select(id => TitleOf(snapshot, id)).ToList(),
                    Consequent = rule.Consequent.Select(id => TitleOf(snapshot, id)).ToList(),
                    Support = rule.Support,
                    Confidence = rule.Confidence,
                    Lift = rule.Lift
                });
            }

            var tree = engine.GetTree(userId);

            if (tree != null)
                model.TreeText = tree.ToText(DescribeCondition);

            return model;
        }

        // ============================================================ helpers
        private static string TitleOf(CinemaSnapshot snapshot, int filmId)
        {
            return snapshot.Data.Films.TryGetValue(filmId, out var film)
                ? film.Title
                : "Film #" + filmId;
        }

        private static string JoinTitles(CinemaSnapshot snapshot, IEnumerable<int> ids)
        {
            return string.Join(" + ", ids.Select(id => TitleOf(snapshot, id)));
        }

        private static string Percent(double value)
        {
            return Math.Round(value * 100).ToString("0", CultureInfo.InvariantCulture);
        }

        private static string Number(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>Turns a raw tree test ("genre:Crime", "yes") into plain English.</summary>
        public static string DescribeCondition(string feature, string value)
        {
            if (feature.StartsWith("genre:", StringComparison.Ordinal))
            {
                string genre = feature.Substring("genre:".Length);
                return value == "yes" ? $"the film is {genre}" : $"the film is not {genre}";
            }

            return feature switch
            {
                "era" => $"it was released {(value == "pre-1990" ? "before 1990" : value == "2010+" ? "in 2010 or later" : "in the " + value)}",
                "length" => $"its runtime is {value}",
                "popularity" => $"its popularity is {value}",
                _ => $"{feature} = {value}"
            };
        }
    }
}
