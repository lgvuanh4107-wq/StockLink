namespace StockLink.ViewModels
{
    public class UserRowViewModel
    {
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Roles { get; set; } = string.Empty;
        public string FacilityName { get; set; } = "-";
        public bool IsActive { get; set; }
    }
}
