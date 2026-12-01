using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Category
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Trường này là bắt buộc")]
        [StringLength(100, ErrorMessage = "Tối đa {1} ký tự")]
        [Display(Name = "Danh mục")]
        public string Name { get; set; } = string.Empty;

        public ICollection<Product> Products { get; set; } = new List<Product>();
    }
}