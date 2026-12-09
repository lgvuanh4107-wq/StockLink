using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class SystemSetting
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Setting key is required.")]
        [StringLength(100)]
        public string Key { get; set; } = string.Empty;

        [Required(ErrorMessage = "Setting value is required.")]
        [StringLength(1000)]
        public string Value { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }
    }
}
