using System.ComponentModel.DataAnnotations;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public enum ShelfLifeCheckStatus
    {
        Normal = 0,
        ExceptionRequired = 1,
        BelowMinimum = 2
    }

    public class ReceiptItemInputViewModel
    {
        public int ProductId { get; set; }

        [Required(ErrorMessage = "Batch number is required.")]
        [StringLength(50)]
        public string BatchNumber { get; set; } = string.Empty;

        public DateOnly ManufactureDate { get; set; }
        public DateOnly ExpiryDate { get; set; }
        public int Quantity { get; set; }
        public decimal UnitCost { get; set; }
    }

    public class ReceiptCreateViewModel
    {
        [Required(ErrorMessage = "Please select a supplier.")]
        public int SupplierId { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }

        public List<ReceiptItemInputViewModel> Items { get; set; } = new();
    }

    public class ProductLookupOptionViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public StorageType StorageType { get; set; }
        public int StandardShelfLifeDays { get; set; }
        public decimal ReferenceCost { get; set; }
    }

    public class ReceiptRowViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public string SupplierCode { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public int ItemCount { get; set; }
        public decimal TotalValue { get; set; }
        public DocumentStatus Status { get; set; }
        public bool HasShelfLifeException { get; set; }
        public bool HasBlockedShelfLife { get; set; }
        public string CreatedByName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class ReceiptsIndexViewModel
    {
        public bool IsSupermarketRestriction { get; set; }
        public bool CanCreate { get; set; }

        public int? SelectedFacilityId { get; set; }
        public int? SelectedSupplierId { get; set; }
        public DocumentStatus? SelectedStatus { get; set; }
        public string? Search { get; set; }

        public double MinNormalRatio { get; set; }
        public double ExceptionRatio { get; set; }

        public List<ReceiptRowViewModel> Receipts { get; set; } = new();
    }

    public class ReceiptLineDetailViewModel
    {
        public StockReceiptItem Item { get; set; } = null!;
        public int TotalShelfLifeDays { get; set; }
        public int RemainingDays { get; set; }
        public double RemainingRatio { get; set; }
        public ShelfLifeCheckStatus ShelfLifeStatus { get; set; }
        public decimal LineTotal => Item.Quantity * Item.UnitCost;
    }

    public class ReceiptDetailsViewModel
    {
        public StockReceipt Receipt { get; set; } = null!;
        public DateOnly ReferenceDate { get; set; }
        public double MinNormalRatio { get; set; }
        public double ExceptionRatio { get; set; }
        public decimal TotalValue { get; set; }
        public bool HasShelfLifeException { get; set; }
        public bool HasBlockedShelfLife { get; set; }

        public bool CanSubmit { get; set; }
        public bool CanApproveOrReject { get; set; }
        public bool IsSameUserMakerCheckerBlocked { get; set; }

        public List<ReceiptLineDetailViewModel> Lines { get; set; } = new();
        public List<DocumentStatusLog> StatusLogs { get; set; } = new();
    }
}
