using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class InventoryItem
    {
        public int Id { get; set; }

        [Display(Name = "Kho")]
        public int WarehouseId { get; set; }
        public Warehouse? Warehouse { get; set; }

        [Display(Name = "Sản phẩm")]
        public int ProductId { get; set; }
        public Product? Product { get; set; }

        [Range(0, int.MaxValue, ErrorMessage = "Số lượng phải từ 0 trở lên")]
        [Display(Name = "Số lượng")]
        public int Quantity { get; set; }
    }
}