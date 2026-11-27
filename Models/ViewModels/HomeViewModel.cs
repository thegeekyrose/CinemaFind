namespace CinemaFind.Models.ViewModels
{
    public class GenreTileViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class HomeViewModel
    {
        public MovieCardViewModel? Featured { get; set; }

        public List<MovieCardViewModel> Recommended { get; set; } = new();
        public bool RecommendedIsColdStart { get; set; }

        public List<MovieCardViewModel> TopRated { get; set; } = new();
        public List<MovieCardViewModel> Newest { get; set; } = new();
        public List<GenreTileViewModel> Genres { get; set; } = new();

        public int FilmCount { get; set; }
        public int UserCount { get; set; }
        public int RatingCount { get; set; }
    }
}
