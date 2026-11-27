using CinemaFind.Models;

namespace CinemaFind.Helpers
{
    /// <summary>
    /// Builds a cinematic gradient "poster" from a film's genres, used when the
    /// film has no PosterUrl (or the image fails to load).
    /// </summary>
    public static class PosterHelper
    {
        private static readonly Dictionary<string, int> Hues =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Action"] = 6,
                ["Adventure"] = 30,
                ["Animation"] = 190,
                ["Comedy"] = 44,
                ["Crime"] = 255,
                ["Drama"] = 272,
                ["Fantasy"] = 300,
                ["Horror"] = 350,
                ["Romance"] = 330,
                ["Science Fiction"] = 210,
                ["Thriller"] = 165
            };

        public static int Hue(string? genre)
        {
            return genre != null && Hues.TryGetValue(genre, out int hue) ? hue : 220;
        }

        public static string Gradient(Film film)
        {
            var names = film.FilmGenres
                .Select(fg => fg.Genre.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            int first = Hue(names.FirstOrDefault());
            int second = names.Count > 1 ? Hue(names[1]) : (first + 35) % 360;

            return $"linear-gradient(155deg, hsl({first}, 62%, 34%) 0%, hsl({second}, 58%, 15%) 100%)";
        }

        /// <summary>CSS class used to colour a rating pill.</summary>
        public static string RatingClass(double? rating)
        {
            if (!rating.HasValue) return "rating-none";
            if (rating.Value >= 8) return "rating-high";
            if (rating.Value >= 6.5) return "rating-mid";
            return "rating-low";
        }
    }
}
