using System.ComponentModel.DataAnnotations;
using StockLink.Models.Enums;

namespace StockLink.Models
{
    public class StockMovement
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }
        public Facility? Facility { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        public int BatchId { get; set; }
        public Batch? Batch { get; set; }

        public MovementType MovementType { get; set; }

        public int QuantityChange { get; set; }
        public int QuantityBefore { get; set; }
        public int QuantityAfter { get; set; }

        [Required]
        [StringLength(50)]
        public string DocumentType { get; set; } = string.Empty;

        public int DocumentId { get; set; }

        [Required]
        [StringLength(30)]
        public string DocumentCode { get; set; } = string.Empty;

        [Required]
        public string CreatedById { get; set; } = string.Empty;
        public ApplicationUser? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [StringLength(500)]
        public string? Note { get; set; }
    }
}
