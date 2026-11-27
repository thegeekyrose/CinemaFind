using System.Net;
using System.Text.Json;
using CinemaFind.Data;
using CinemaFind.Models;
using Microsoft.EntityFrameworkCore;

namespace CinemaFind.Services
{
    /// <summary>
    /// Finds and downloads a poster for every film whose PosterUrl is empty.
    ///
    /// The poster comes from the film's English Wikipedia article (the lead image of a
    /// film article is its poster). The image is saved under wwwroot/posters and the
    /// film's PosterUrl is set to the local path (for example "/posters/film-12.jpg"),
    /// so the site keeps working without hot-linking any external server.
    ///
    /// Safe to run repeatedly: films that already have a PosterUrl are skipped, and
    /// films for which nothing is found simply keep the generated gradient poster.
    /// No API key is needed, but an internet connection is. The import is deliberately
    /// slow (about one request per second) because Wikimedia rate-limits fast clients.
    /// </summary>
    public sealed class PosterImporter : IDisposable
    {
        private static readonly TimeSpan PauseBetweenRequests = TimeSpan.FromMilliseconds(800);
        private const int MaxAttempts = 6;

        // Wikipedia titles that cannot be guessed from "<title> (<year> film)".
        private static readonly Dictionary<string, string> TitleOverrides =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Star Wars: Episode IV - A New Hope"] = "Star Wars (film)",
                ["Star Wars: Episode V - The Empire Strikes Back"] = "The Empire Strikes Back",
                ["Mission: Impossible - Fallout"] = "Mission: Impossible – Fallout"
            };

        private readonly HttpClient _http;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly IRecommendationService _recommendations;
        private readonly ILogger<PosterImporter> _logger;

        public PosterImporter(
            ApplicationDbContext context,
            IWebHostEnvironment environment,
            IRecommendationService recommendations,
            IConfiguration configuration,
            ILogger<PosterImporter> logger)
        {
            _context = context;
            _environment = environment;
            _recommendations = recommendations;
            _logger = logger;

            // Wikimedia asks clients to identify themselves. Optionally put your e-mail in
            // appsettings.Development.json:  "PosterImport": { "Contact": "you@example.com" }
            string contact = configuration["PosterImport:Contact"] ?? "local development";

            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"CinemaFind/2.0 ({contact})");
        }

        public void Dispose()
        {
            _http.Dispose();
        }

        public async Task ImportMissingAsync(CancellationToken cancellationToken = default)
        {
            var films = await _context.Films
                .Where(f => f.PosterUrl == null || f.PosterUrl == "")
                .OrderBy(f => f.Id)
                .ToListAsync(cancellationToken);

            if (films.Count == 0)
                return;

            string folder = Path.Combine(_environment.WebRootPath, "posters");
            Directory.CreateDirectory(folder);

            _logger.LogInformation(
                "Poster import: looking for {Count} posters (about one request per second, this takes a few minutes)...",
                films.Count);

            int processed = 0;
            int found = 0;
            int consecutiveErrors = 0;

            foreach (var film in films)
            {
                processed++;

                try
                {
                    var lookup = await FindPosterAsync(film, cancellationToken);

                    if (lookup.ImageUrl != null)
                    {
                        string? localPath = await DownloadAsync(film, lookup.ImageUrl, folder, cancellationToken);

                        if (localPath != null)
                        {
                            film.PosterUrl = localPath;
                            found++;
                            _logger.LogInformation("Poster {Done}/{Total}: {Title} - OK", processed, films.Count, film.Title);
                        }
                        else
                        {
                            _logger.LogInformation("Poster {Done}/{Total}: {Title} - image could not be downloaded", processed, films.Count, film.Title);
                        }
                    }
                    else
                    {
                        _logger.LogInformation("Poster {Done}/{Total}: {Title} - not found [{Details}]",
                            processed, films.Count, film.Title, lookup.Details);
                    }

                    consecutiveErrors = 0;
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                                           (ex is HttpRequestException || ex is TaskCanceledException))
                {
                    consecutiveErrors++;

                    _logger.LogWarning("Poster {Done}/{Total}: {Title} - request failed ({Message})",
                        processed, films.Count, film.Title, ex.Message);

                    if (consecutiveErrors >= 3)
                    {
                        _logger.LogWarning("Poster import stopped after repeated errors (see above). It continues on the next start.");
                        break;
                    }
                }

                if (processed % 10 == 0)
                {
                    await _context.SaveChangesAsync(cancellationToken);
                    _recommendations.Invalidate();   // so the pages pick up the new posters
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            _recommendations.Invalidate();

            _logger.LogInformation("Poster import finished: {Found} of {Total} posters downloaded.", found, films.Count);
        }

        // ------------------------------------------------------------------ lookup
        private sealed record PosterLookup(string? ImageUrl, string Details);

        private enum PageStatus
        {
            Missing,
            NoImage,
            Found
        }

        private sealed record PageResult(PageStatus Status, string? ImageUrl, string? Description);

        private async Task<PosterLookup> FindPosterAsync(Film film, CancellationToken cancellationToken)
        {
            int? year = film.ReleaseDate?.Year;

            // Wikipedia writes dashes in titles as en dashes.
            string title = film.Title.Replace(" - ", " – ");

            // (page title, must the short description say "film"?)
            var candidates = new List<(string Title, bool RequireFilmDescription)>();

            if (TitleOverrides.TryGetValue(film.Title, out var overrideTitle))
            {
                candidates.Add((overrideTitle, false));
            }
            else
            {
                if (year.HasValue)
                    candidates.Add(($"{title} ({year} film)", false));

                candidates.Add(($"{title} (film)", false));

                // The bare title may be a book, a song, ... so the page must describe a film.
                candidates.Add((title, true));
            }

            var notes = new List<string>();

            foreach (var candidate in candidates)
            {
                var page = await QueryPageAsync(candidate.Title, cancellationToken);

                if (page.Status != PageStatus.Found)
                {
                    string reason = page.Status == PageStatus.Missing ? "no such page" : "page has no image";
                    notes.Add($"'{candidate.Title}': {reason}");
                    continue;
                }

                if (candidate.RequireFilmDescription &&
                    (page.Description == null ||
                     !page.Description.Contains("film", StringComparison.OrdinalIgnoreCase)))
                {
                    notes.Add($"'{candidate.Title}': skipped, description is '{page.Description}'");
                    continue;
                }

                return new PosterLookup(page.ImageUrl, "ok");
            }

            return new PosterLookup(null, string.Join("; ", notes));
        }

        private async Task<PageResult> QueryPageAsync(string pageTitle, CancellationToken cancellationToken)
        {
            // pilicense=any is essential: by default only FREELY licensed images are returned,
            // and film posters are non-free.
            string url =
                "https://en.wikipedia.org/w/api.php?action=query&format=json&redirects=1" +
                "&prop=pageimages%7Cpageprops&piprop=thumbnail&pithumbsize=500&pilicense=any" +
                "&ppprop=wikibase-shortdesc&titles=" + Uri.EscapeDataString(pageTitle);

            using var response = await GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(cancellationToken);

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException)
            {
                return new PageResult(PageStatus.Missing, null, null);
            }

            using (document)
            {
                if (!document.RootElement.TryGetProperty("query", out var query) ||
                    !query.TryGetProperty("pages", out var pages))
                {
                    return new PageResult(PageStatus.Missing, null, null);
                }

                foreach (var entry in pages.EnumerateObject())
                {
                    var page = entry.Value;

                    if (page.TryGetProperty("missing", out _))
                        continue;

                    if (!page.TryGetProperty("thumbnail", out var thumbnail) ||
                        !thumbnail.TryGetProperty("source", out var source))
                    {
                        return new PageResult(PageStatus.NoImage, null, null);
                    }

                    string? imageUrl = source.GetString();

                    if (string.IsNullOrEmpty(imageUrl))
                        return new PageResult(PageStatus.NoImage, null, null);

                    string? description = null;

                    if (page.TryGetProperty("pageprops", out var props) &&
                        props.TryGetProperty("wikibase-shortdesc", out var shortDescription))
                    {
                        description = shortDescription.GetString();
                    }

                    return new PageResult(PageStatus.Found, imageUrl, description);
                }
            }

            return new PageResult(PageStatus.Missing, null, null);
        }

        // ---------------------------------------------------------------- download
        private async Task<string?> DownloadAsync(
            Film film,
            string imageUrl,
            string folder,
            CancellationToken cancellationToken)
        {
            using var response = await GetAsync(imageUrl, cancellationToken);
            response.EnsureSuccessStatusCode();

            string? mediaType = response.Content.Headers.ContentType?.MediaType;

            if (mediaType == null || !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return null;

            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);

            if (bytes.Length < 1000)
                return null;

            string extension = Path.GetExtension(new Uri(imageUrl).AbsolutePath).ToLowerInvariant();

            if (extension != ".jpg" && extension != ".jpeg" && extension != ".png" && extension != ".webp")
                extension = ".jpg";

            string fileName = $"film-{film.Id}{extension}";

            await File.WriteAllBytesAsync(Path.Combine(folder, fileName), bytes, cancellationToken);

            return "/posters/" + fileName;
        }

        // ----------------------------------------------------------------- http
        /// <summary>
        /// GET with a pause before every request and automatic waiting + retry when the
        /// server answers "429 Too Many Requests" (or 503).
        /// </summary>
        private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken cancellationToken)
        {
            for (int attempt = 1; ; attempt++)
            {
                await Task.Delay(PauseBetweenRequests, cancellationToken);

                var response = await _http.GetAsync(url, cancellationToken);

                if (response.StatusCode != HttpStatusCode.TooManyRequests &&
                    response.StatusCode != HttpStatusCode.ServiceUnavailable)
                {
                    return response;
                }

                TimeSpan wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * attempt);
                response.Dispose();

                if (attempt >= MaxAttempts)
                {
                    throw new HttpRequestException(
                        $"The server keeps asking us to slow down (HTTP 429) - gave up after {attempt} attempts.");
                }

                if (wait < TimeSpan.FromSeconds(5))
                    wait = TimeSpan.FromSeconds(5);

                if (wait > TimeSpan.FromSeconds(120))
                    wait = TimeSpan.FromSeconds(120);

                _logger.LogWarning("Server asked us to slow down - waiting {Seconds} s (attempt {Attempt}/{Max})...",
                    (int)wait.TotalSeconds, attempt, MaxAttempts);

                await Task.Delay(wait, cancellationToken);
            }
        }
    }
}
 