using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class TransferOrderItem
    {
        public int Id { get; set; }

        public int TransferOrderId { get; set; }
        public TransferOrder? TransferOrder { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        public int? BatchId { get; set; }
        public Batch? Batch { get; set; }

        public int RequestedQuantity { get; set; }
        public int? ShippedQuantity { get; set; }
        public int? ReceivedQuantity { get; set; }

        [StringLength(300, ErrorMessage = "Maximum {1} characters.")]
        public string? DiscrepancyReason { get; set; }
    }
}
