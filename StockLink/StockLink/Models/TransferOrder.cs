using System.ComponentModel.DataAnnotations;
using StockLink.Models.Enums;

namespace StockLink.Models
{
    public class TransferOrder
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Transfer order code is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string Code { get; set; } = string.Empty;

        public int FromFacilityId { get; set; }
        public Facility? FromFacility { get; set; }

        public int ToFacilityId { get; set; }
        public Facility? ToFacility { get; set; }

        public bool IsUrgent { get; set; }

        [StringLength(500, ErrorMessage = "Maximum {1} characters.")]
        public string? Reason { get; set; }

        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        public string? CarrierName { get; set; }

        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string? VehiclePlate { get; set; }

        public TransferOrderStatus Status { get; set; } = TransferOrderStatus.Draft;

        [Required]
        public string CreatedById { get; set; } = string.Empty;
        public ApplicationUser? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string? ApprovedById { get; set; }
        public ApplicationUser? ApprovedBy { get; set; }

        public DateTime? ApprovedAt { get; set; }

        public string? ShippedById { get; set; }
        public ApplicationUser? ShippedBy { get; set; }

        public DateTime? ShippedAt { get; set; }

        public string? ReceivedById { get; set; }
        public ApplicationUser? ReceivedBy { get; set; }

        public DateTime? ReceivedAt { get; set; }

        public ICollection<TransferOrderItem> Items { get; set; } = new List<TransferOrderItem>();
    }
}
