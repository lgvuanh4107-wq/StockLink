using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Product
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập mã sản phẩm")]
        [StringLength(30, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Mã SP")]
        public string Code { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập tên sản phẩm")]
        [StringLength(150, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Tên sản phẩm")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập đơn vị tính")]
        [StringLength(20, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Đơn vị")]
        public string Unit { get; set; } = string.Empty;

        [Range(0, 1000000000, ErrorMessage = "Giá phải từ 0 trở lên")]
        [Display(Name = "Giá (VNĐ)")]
        public decimal Price { get; set; }

        [Display(Name = "Danh mục")]
        public int CategoryId { get; set; }
        public Category? Category { get; set; }

        public ICollection<InventoryItem> Inventories { get; set; } = new List<InventoryItem>();
    }
}