using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class StockReceiptItem
    {
        public int Id { get; set; }

        public int StockReceiptId { get; set; }
        public StockReceipt? StockReceipt { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        [Required(ErrorMessage = "Batch number is required.")]
        [StringLength(50, ErrorMessage = "Maximum {1} characters.")]
        public string BatchNumber { get; set; } = string.Empty;

        public DateOnly ManufactureDate { get; set; }
        public DateOnly ExpiryDate { get; set; }

        public int Quantity { get; set; }
        public decimal UnitCost { get; set; }

        public int? BatchId { get; set; }
        public Batch? Batch { get; set; }
    }
}
