using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Category
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Category name is required.")]
        [StringLength(100, ErrorMessage = "Maximum {1} characters.")]
        public string Name { get; set; } = string.Empty;

        [StringLength(500, ErrorMessage = "Maximum {1} characters.")]
        public string? Description { get; set; }

        public ICollection<Product> Products { get; set; } = new List<Product>();
    }
}
