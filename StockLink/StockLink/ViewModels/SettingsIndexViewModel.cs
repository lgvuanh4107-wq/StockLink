using StockLink.Models;

namespace StockLink.ViewModels
{
    public class SystemSettingEditItem
    {
        public int Id { get; set; }
        public string Key { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string? Description { get; set; }
    }

    public class SettingsIndexViewModel
    {
        public List<SystemSettingEditItem> Settings { get; set; } = new();
        public List<TransitTime> TransitTimes { get; set; } = new();
    }
}
