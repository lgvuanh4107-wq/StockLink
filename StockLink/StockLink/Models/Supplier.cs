using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Supplier
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Supplier code is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string Code { get; set; } = string.Empty;

        [Required(ErrorMessage = "Supplier name is required.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        public string Name { get; set; } = string.Empty;

        [StringLength(100, ErrorMessage = "Maximum {1} characters.")]
        public string? ContactName { get; set; }

        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string? Phone { get; set; }

        [EmailAddress(ErrorMessage = "Invalid email address.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        public string? Email { get; set; }

        [StringLength(250, ErrorMessage = "Maximum {1} characters.")]
        public string? Address { get; set; }

        public bool IsActive { get; set; } = true;

        public ICollection<Batch> Batches { get; set; } = new List<Batch>();
        public ICollection<StockReceipt> StockReceipts { get; set; } = new List<StockReceipt>();
    }
}
