namespace CinemaFind.Models.ViewModels
{
    public class MovieDetailsViewModel
    {
        public Film Film { get; set; } = null!;

        public double? AverageRating { get; set; }

        public int RatingCount { get; set; }

        public int? UserRating { get; set; }

        public int? ViewingProgress { get; set; }

        public bool HasViewingHistory { get; set; }

        public string? Director { get; set; }

        public List<string> Cast { get; set; } = new();

        /// <summary>Personal match for the signed-in user (null if anonymous or already seen).</summary>
        public RecommendedFilmViewModel? Match { get; set; }

        /// <summary>"Viewers also watched" (Apriori) with a genre-similarity fallback.</summary>
        public List<MovieCardViewModel> AlsoWatched { get; set; } = new();
    }
}
