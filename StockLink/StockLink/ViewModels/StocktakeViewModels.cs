using System.ComponentModel.DataAnnotations;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public class StocktakeCreateViewModel
    {
        public int? CategoryId { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }
    }

    public class StocktakeCountLineInputViewModel
    {
        public int ItemId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string BatchNumber { get; set; } = string.Empty;
        public string? Barcode { get; set; }
        public DateOnly ExpiryDate { get; set; }
        public decimal UnitCost { get; set; }
        public int BookQuantity { get; set; }
        public int CountedQuantity { get; set; }

        [StringLength(300)]
        public string? Reason { get; set; }
    }

    public class StocktakeEditCountViewModel
    {
        public int StocktakeId { get; set; }
        public int FacilityId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public string CategoryScope { get; set; } = "All Categories";
        public string? Note { get; set; }
        public decimal ValueThreshold { get; set; }
        public decimal PercentThreshold { get; set; }
        public bool CreatorIsFacilityManager { get; set; }

        public List<StocktakeCountLineInputViewModel> Items { get; set; } = new();
    }

    public class StocktakeRowViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public string CategoryScope { get; set; } = "All Categories";
        public int ItemCount { get; set; }
        public decimal TotalVarianceValue { get; set; }
        public decimal VariancePercent { get; set; }
        public bool RequiresSupplyChainApproval { get; set; }
        public DocumentStatus Status { get; set; }
        public string CreatedByName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class StocktakesIndexViewModel
    {
        public bool CanCreate { get; set; }
        public decimal ValueThreshold { get; set; }
        public decimal PercentThreshold { get; set; }

        public int? SelectedFacilityId { get; set; }
        public DocumentStatus? SelectedStatus { get; set; }
        public string? Search { get; set; }

        public List<StocktakeRowViewModel> Stocktakes { get; set; } = new();
    }

    public class StocktakeDetailsViewModel
    {
        public Stocktake Stocktake { get; set; } = null!;
        public decimal ValueThreshold { get; set; }
        public decimal PercentThreshold { get; set; }
        public decimal TotalVarianceValue { get; set; }
        public decimal VariancePercent { get; set; }
        public int TotalBookQty { get; set; }
        public int TotalCountedQty { get; set; }
        public int NonZeroVarianceCount { get; set; }
        public bool RequiresSupplyChainApproval { get; set; }
        public string ApprovalRoutingDescription { get; set; } = string.Empty;

        public bool CanEditCount { get; set; }
        public bool CanSubmit { get; set; }
        public bool CanApproveOrReject { get; set; }
        public bool IsSameUserMakerCheckerBlocked { get; set; }

        public List<DocumentStatusLog> StatusLogs { get; set; } = new();
    }
}
