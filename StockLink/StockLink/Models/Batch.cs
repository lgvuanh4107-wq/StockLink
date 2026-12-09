using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class Batch
    {
        public int Id { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        [Required(ErrorMessage = "Batch number is required.")]
        [StringLength(50, ErrorMessage = "Maximum {1} characters.")]
        public string BatchNumber { get; set; } = string.Empty;

        public DateOnly ManufactureDate { get; set; }
        public DateOnly ExpiryDate { get; set; }

        public int? SupplierId { get; set; }
        public Supplier? Supplier { get; set; }

        public decimal UnitCost { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<StockLot> StockLots { get; set; } = new List<StockLot>();
    }
}
