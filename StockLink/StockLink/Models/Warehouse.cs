using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Warehouse
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tên kho")]
        [StringLength(100, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Tên kho")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ")]
        [StringLength(200, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Địa chỉ")]
        public string Address { get; set; } = string.Empty;

        [StringLength(20, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Điện thoại")]
        public string? Phone { get; set; }

        public ICollection<InventoryItem> Inventories { get; set; } = new List<InventoryItem>();
    }
}