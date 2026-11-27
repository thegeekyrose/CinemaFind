using CinemaFind.Services;

namespace CinemaFind.Models.ViewModels
{
    public class TasteProfileViewModel
    {
        public int RatingsCount { get; set; }
        public int WatchedCount { get; set; }
        public int CompletedCount { get; set; }
        public double? AverageGivenRating { get; set; }
        public List<string> TopGenres { get; set; } = new();

        /// <summary>DBSCAN cluster of the user (null = noise / not enough data).</summary>
        public int? ClusterId { get; set; }
        public int ClusterSize { get; set; }
        public List<string> ClusterGenres { get; set; } = new();
    }

    public class RecommendedFilmViewModel
    {
        public MovieCardViewModel Card { get; set; } = null!;

        /// <summary>Final hybrid score, 0..1</summary>
        public double Score { get; set; }
        public int MatchPercent { get; set; }

        public double Id3Probability { get; set; }
        public double AprioriConfidence { get; set; }
        public double ClusterShare { get; set; }
        public bool HasTree { get; set; }
        public bool IsPopularFallback { get; set; }

        public string ShortReason { get; set; } = string.Empty;
        public List<string> Reasons { get; set; } = new();

        /// <summary>The conditions followed in the user's decision tree.</summary>
        public List<string> DecisionPath { get; set; } = new();
    }

    public class RecommendationsViewModel
    {
        public string DisplayName { get; set; } = string.Empty;
        public TasteProfileViewModel Taste { get; set; } = new();
        public List<RecommendedFilmViewModel> Items { get; set; } = new();

        /// <summary>True when the user has too little history for personalised results.</summary>
        public bool IsColdStart { get; set; }
    }

    public class ClusterInfoViewModel
    {
        public int Id { get; set; }
        public int Size { get; set; }
        public List<string> TopGenres { get; set; } = new();
        public bool IsCurrentUserCluster { get; set; }
    }

    public class RuleViewModel
    {
        public List<string> Antecedent { get; set; } = new();
        public List<string> Consequent { get; set; } = new();
        public double Support { get; set; }
        public double Confidence { get; set; }
        public double Lift { get; set; }
    }

    public class InsightsViewModel
    {
        public RecommendationSettings Settings { get; set; } = new();

        public int TotalUsers { get; set; }
        public int ClusteredUsers { get; set; }
        public int NoiseUsers { get; set; }
        public int FilmCount { get; set; }
        public int RatingCount { get; set; }
        public List<ClusterInfoViewModel> Clusters { get; set; } = new();

        public int FrequentItemsetCount { get; set; }
        public int RuleCount { get; set; }
        public List<RuleViewModel> TopRules { get; set; } = new();

        /// <summary>Text dump of the current user's ID3 tree (null = not enough ratings).</summary>
        public string? TreeText { get; set; }
        public int UserRatingsCount { get; set; }

        public EvaluationResult Evaluation { get; set; } = null!;
    }
}
