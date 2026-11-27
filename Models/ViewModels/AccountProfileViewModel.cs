namespace CinemaFind.Models.ViewModels
{
    public class HistoryItemViewModel
    {
        public Film Film { get; set; } = null!;
        public DateTime ViewedAt { get; set; }
        public int Progress { get; set; }
        public bool Completed { get; set; }
        public int? Score { get; set; }
    }

    public class AccountProfileViewModel
    {
        public string DisplayName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string? ProfilePictureUrl { get; set; }

        public TasteProfileViewModel Taste { get; set; } = new();

        public List<HistoryItemViewModel> History { get; set; } = new();
    }
}
