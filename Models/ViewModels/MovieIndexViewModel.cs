using Microsoft.AspNetCore.Mvc.Rendering;
using System.ComponentModel.DataAnnotations;

namespace CinemaFind.Models.ViewModels
{
    public class MovieIndexViewModel
    {
        // ----- results (filled by the controller, never bound from the query) -----
        public List<MovieCardViewModel> Movies { get; set; } = new();

        public List<SelectListItem> Genres { get; set; } = new();

        // ----- criteria (bound from the query string) -----
        public string? SearchQuery { get; set; }

        /// <summary>Genre filter: a film matches if it has ANY of the selected genres.</summary>
        public List<int> SelectedGenreIds { get; set; } = new();

        [Range(1888, 2100, ErrorMessage = "Enter a valid release year.")]
        public int? FromYear { get; set; }

        [Range(1888, 2100, ErrorMessage = "Enter a valid release year.")]
        public int? ToYear { get; set; }

        [Range(0, 10, ErrorMessage = "Minimum rating must be between 0 and 10.")]
        public double? MinRating { get; set; }

        [Range(1, 1000, ErrorMessage = "Enter a valid runtime.")]
        public int? MaxRuntime { get; set; }

        /// <summary>title | title_desc | year_desc | year | rating | runtime | popular</summary>
        public string SortOrder { get; set; } = "title";

        // ----- algorithm metrics shown in the UI -----
        public int TotalFilms { get; set; }

        public int SearchComparisons { get; set; }

        public double SearchMilliseconds { get; set; }

        public double SortMilliseconds { get; set; }

        public bool HasActiveFilters =>
            !string.IsNullOrWhiteSpace(SearchQuery) ||
            SelectedGenreIds.Count > 0 ||
            FromYear.HasValue || ToYear.HasValue ||
            MinRating.HasValue || MaxRuntime.HasValue;
    }
}
