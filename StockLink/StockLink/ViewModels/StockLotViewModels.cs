using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public enum LotExpiryStatus
    {
        Valid = 0,
        NearExpiry = 1,
        Expired = 2
    }

    public class StockLotRowViewModel
    {
        public int Id { get; set; }
        public int FacilityId { get; set; }
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;

        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string? Barcode { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public StorageType StorageType { get; set; }
        public int ExpiryWarningDays { get; set; }

        public int BatchId { get; set; }
        public string BatchNumber { get; set; } = string.Empty;
        public DateOnly ManufactureDate { get; set; }
        public DateOnly ExpiryDate { get; set; }
        public decimal UnitCost { get; set; }

        public int QuantityOnHand { get; set; }
        public int QuantityReserved { get; set; }
        public int QuantityAvailable => QuantityOnHand - QuantityReserved;
        public decimal TotalValue => QuantityOnHand * UnitCost;

        public int RemainingDays { get; set; }
        public LotExpiryStatus ExpiryStatus { get; set; }
    }

    public class StockLotsIndexViewModel
    {
        public DateOnly Today { get; set; }

        // Filters
        public int? SelectedFacilityId { get; set; }
        public int? SelectedCategoryId { get; set; }
        public StorageType? SelectedStorageType { get; set; }
        public string SelectedExpiryStatus { get; set; } = "All";
        public string? Search { get; set; }
        public bool IncludeZeroStock { get; set; }

        // Top KPI Cards
        public int TotalAvailableUnits { get; set; }
        public decimal TotalOnHandValue { get; set; }
        public int NearExpiryLotsCount { get; set; }
        public int ExpiredLotsCount { get; set; }

        public List<StockLotRowViewModel> Lots { get; set; } = new();
    }

    public class StockLotDetailsViewModel
    {
        public StockLot Lot { get; set; } = null!;
        public DateOnly Today { get; set; }
        public int RemainingDays { get; set; }
        public LotExpiryStatus ExpiryStatus { get; set; }
        public List<StockMovement> Movements { get; set; } = new();
    }
}
