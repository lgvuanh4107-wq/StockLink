using System.ComponentModel.DataAnnotations;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public class SaleLineInputViewModel
    {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }

    public class RecordSaleViewModel
    {
        [StringLength(500)]
        public string? Reason { get; set; } = "End-of-day POS sales";

        public List<SaleLineInputViewModel> Items { get; set; } = new();
    }

    public class SaleProductOptionViewModel
    {
        public int ProductId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public StorageType StorageType { get; set; }
        public int AvailableQuantity { get; set; }
        public decimal EstimatedUnitCost { get; set; }
    }

    public class IssueLotLineInputViewModel
    {
        public int StockLotId { get; set; }
        public int Quantity { get; set; }

        [StringLength(300)]
        public string? Note { get; set; }
    }

    public class IssueCreateViewModel
    {
        public IssueType IssueType { get; set; } = IssueType.Disposal;

        [Required(ErrorMessage = "Reason is required.")]
        [StringLength(500)]
        public string Reason { get; set; } = string.Empty;

        public List<IssueLotLineInputViewModel> Items { get; set; } = new();
    }

    public class IssueLotOptionViewModel
    {
        public int StockLotId { get; set; }
        public int BatchId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public StorageType StorageType { get; set; }
        public string BatchNumber { get; set; } = string.Empty;
        public DateOnly ExpiryDate { get; set; }
        public int RemainingDays { get; set; }
        public LotExpiryStatus ExpiryStatus { get; set; }
        public int AvailableQuantity { get; set; }
        public decimal UnitCost { get; set; }
    }

    public class IssueRowViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public IssueType IssueType { get; set; }
        public DocumentStatus Status { get; set; }
        public int ItemCount { get; set; }
        public decimal TotalValue { get; set; }
        public bool RequiresSupplyChainApproval { get; set; }
        public string CreatedByName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class IssuesIndexViewModel
    {
        public bool CanRecordDailySale { get; set; }
        public bool CanCreateDisposal { get; set; }
        public bool CanCreateReturnToSupplier { get; set; }
        public decimal DisposalApprovalThreshold { get; set; }

        public int? SelectedFacilityId { get; set; }
        public IssueType? SelectedIssueType { get; set; }
        public DocumentStatus? SelectedStatus { get; set; }
        public string? Search { get; set; }

        public List<IssueRowViewModel> Issues { get; set; } = new();
    }

    public class IssueDetailsViewModel
    {
        public StockIssue Issue { get; set; } = null!;
        public DateOnly Today { get; set; }
        public decimal DisposalApprovalThreshold { get; set; }
        public bool CreatorIsFacilityManager { get; set; }
        public bool RequiresSupplyChainManagerApproval { get; set; }
        public string ApprovalRoutingDescription { get; set; } = string.Empty;

        public bool CanSubmit { get; set; }
        public bool CanApproveOrReject { get; set; }
        public bool IsSameUserMakerCheckerBlocked { get; set; }

        public List<DocumentStatusLog> StatusLogs { get; set; } = new();
    }
}
