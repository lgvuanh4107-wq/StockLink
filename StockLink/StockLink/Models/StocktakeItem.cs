using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class StocktakeItem
    {
        public int Id { get; set; }

        public int StocktakeId { get; set; }
        public Stocktake? Stocktake { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        public int BatchId { get; set; }
        public Batch? Batch { get; set; }

        public int BookQuantity { get; set; }
        public int CountedQuantity { get; set; }
        public int Variance { get; set; }

        [StringLength(300, ErrorMessage = "Maximum {1} characters.")]
        public string? Reason { get; set; }
    }
}
