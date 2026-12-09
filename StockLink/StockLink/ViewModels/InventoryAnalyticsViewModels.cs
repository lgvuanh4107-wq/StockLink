using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public enum StockHealthStatus
    {
        OutOfStock = 0,
        CriticalLow = 1,
        LowStock = 2,
        Optimal = 3,
        Surplus = 4
    }

    public class FacilityProductAnalyticsDto
    {
        public int FacilityId { get; set; }
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public FacilityType FacilityType { get; set; }
        public string Province { get; set; } = string.Empty;
        public Region Region { get; set; }

        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public StorageType StorageType { get; set; }
        public decimal ReferenceCost { get; set; }

        public int AvailableStock { get; set; }
        public int OnHandStock { get; set; }
        public int ReservedStock { get; set; }
        public int ExpiredStock { get; set; }
        public int NearExpiryStock { get; set; }
        public decimal StockValue { get; set; }

        public decimal AvgDailySales7d { get; set; }
        public decimal AvgDailySales3d { get; set; }
        public decimal EffectiveDailyDemand { get; set; }
        public bool IsDemandSurge => AvgDailySales3d > AvgDailySales7d * 1.25m && AvgDailySales3d >= 3m;

        public decimal LeadTimeDays { get; set; }
        public int MinStock { get; set; }
        public int TargetStock { get; set; }
        public decimal? DaysOfSupply { get; set; }

        public StockHealthStatus Status { get; set; }

        public int SuggestedReplenishmentQty => Math.Max(0, TargetStock - AvailableStock);
        public int SurplusTransferableQty => Math.Max(0, AvailableStock - TargetStock);
    }
}
