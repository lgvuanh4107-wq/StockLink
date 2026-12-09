using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class AiQueryLog
    {
        public int Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser? User { get; set; }

        [Required]
        [StringLength(1000)]
        public string Question { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string QueryCategory { get; set; } = string.Empty;

        public bool IsSuccess { get; set; }

        [StringLength(1000)]
        public string? ErrorMessage { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
