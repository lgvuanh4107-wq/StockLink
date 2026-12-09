using System.ComponentModel.DataAnnotations;
using StockLink.Models.Enums;

namespace StockLink.Models
{
    public class StockReceipt
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Receipt code is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string Code { get; set; } = string.Empty;

        public int FacilityId { get; set; }
        public Facility? Facility { get; set; }

        public int SupplierId { get; set; }
        public Supplier? Supplier { get; set; }

        public DocumentStatus Status { get; set; } = DocumentStatus.Draft;

        [StringLength(500, ErrorMessage = "Maximum {1} characters.")]
        public string? Note { get; set; }

        [Required]
        public string CreatedById { get; set; } = string.Empty;
        public ApplicationUser? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string? ApprovedById { get; set; }
        public ApplicationUser? ApprovedBy { get; set; }

        public DateTime? ApprovedAt { get; set; }

        public ICollection<StockReceiptItem> Items { get; set; } = new List<StockReceiptItem>();
    }
}
