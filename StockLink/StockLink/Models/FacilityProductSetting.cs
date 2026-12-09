namespace StockLink.Models
{
    public class FacilityProductSetting
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }
        public Facility? Facility { get; set; }

        public int ProductId { get; set; }
        public Product? Product { get; set; }

        public int? MinStockOverride { get; set; }
        public int? TargetStockOverride { get; set; }
    }
}
