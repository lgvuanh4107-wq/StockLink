using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class StockIssueItem
    {
        public int Id { get; set; }

        public int StockIssueId { get; set; }
        public StockIssue? StockIssue { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        public int BatchId { get; set; }
        public Batch? Batch { get; set; }

        public int Quantity { get; set; }
        public decimal UnitCost { get; set; }

        [StringLength(300, ErrorMessage = "Maximum {1} characters.")]
        public string? Note { get; set; }
    }
}
