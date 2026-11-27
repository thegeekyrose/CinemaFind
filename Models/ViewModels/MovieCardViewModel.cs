namespace CinemaFind.Models.ViewModels
{
    /// <summary>A film plus the aggregated data needed to draw a movie card.</summary>
    public class MovieCardViewModel
    {
        public Film Film { get; set; } = null!;

        public double? AverageRating { get; set; }

        public int RatingCount { get; set; }

        /// <summary>How many users have this film in their viewing history.</summary>
        public int ViewCount { get; set; }

        public string? Director { get; set; }

        public List<string> Cast { get; set; } = new();

        /// <summary>Personalised match (0-100), only set for recommendations.</summary>
        public int? MatchPercent { get; set; }

        /// <summary>Short explanation shown on hover ("Because you watched ...").</summary>
        public string? Reason { get; set; }

        public MovieCardViewModel WithMatch(int? matchPercent, string? reason)
        {
            return new MovieCardViewModel
            {
                Film = Film,
                AverageRating = AverageRating,
                RatingCount = RatingCount,
                ViewCount = ViewCount,
                Director = Director,
                Cast = Cast,
                MatchPercent = matchPercent,
                Reason = reason
            };
        }
    }
}
