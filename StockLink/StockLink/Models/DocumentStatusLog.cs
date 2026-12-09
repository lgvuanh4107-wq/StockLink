using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class DocumentStatusLog
    {
        public int Id { get; set; }

        [Required]
        [StringLength(50)]
        public string DocumentType { get; set; } = string.Empty;

        public int DocumentId { get; set; }

        [StringLength(50)]
        public string FromStatus { get; set; } = string.Empty;

        [Required]
        [StringLength(50)]
        public string ToStatus { get; set; } = string.Empty;

        [Required]
        public string ChangedById { get; set; } = string.Empty;
        public ApplicationUser? ChangedBy { get; set; }

        public DateTime ChangedAt { get; set; } = DateTime.UtcNow;

        [StringLength(500)]
        public string? Note { get; set; }
    }
}
