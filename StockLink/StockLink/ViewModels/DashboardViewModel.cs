using StockLink.Models;

namespace StockLink.ViewModels
{
    public class DashboardViewModel
    {
        public int WarehouseCount { get; set; }
        public int ProductCount { get; set; }
        public int TotalQuantity { get; set; }
        public List<InventoryItem> LowStock { get; set; } = new();
    }
}