using System.ComponentModel.DataAnnotations;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public class TransferItemInputViewModel
    {
        public int ProductId { get; set; }
        public int RequestedQuantity { get; set; }
    }

    public class TransferCreateViewModel
    {
        [Required(ErrorMessage = "Please select an origin facility.")]
        public int FromFacilityId { get; set; }

        [Required(ErrorMessage = "Please select a destination facility.")]
        public int ToFacilityId { get; set; }

        public bool IsUrgent { get; set; }

        [StringLength(500)]
        public string? Reason { get; set; }

        public List<TransferItemInputViewModel> Items { get; set; } = new();
    }

    public class TransferRowViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FromFacilityCode { get; set; } = string.Empty;
        public string FromFacilityName { get; set; } = string.Empty;
        public string ToFacilityCode { get; set; } = string.Empty;
        public string ToFacilityName { get; set; } = string.Empty;
        public bool IsUrgent { get; set; }
        public TransferOrderStatus Status { get; set; }
        public int ItemCount { get; set; }
        public int TotalRequestedQty { get; set; }
        public string? CarrierName { get; set; }
        public string? VehiclePlate { get; set; }
        public string CreatedByName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class TransfersIndexViewModel
    {
        public bool CanCreate { get; set; }
        public int? SelectedFacilityId { get; set; }
        public TransferOrderStatus? SelectedStatus { get; set; }
        public bool? SelectedIsUrgent { get; set; }
        public string? Search { get; set; }

        public List<TransferRowViewModel> Orders { get; set; } = new();
    }

    public class ShipItemInputViewModel
    {
        public int ItemId { get; set; }
        public int ShippedQuantity { get; set; }
    }

    public class ShipTransferInputViewModel
    {
        public int OrderId { get; set; }

        [StringLength(150)]
        public string? CarrierName { get; set; }

        [StringLength(30)]
        public string? VehiclePlate { get; set; }

        public List<ShipItemInputViewModel> Items { get; set; } = new();
    }

    public class ReceiveItemInputViewModel
    {
        public int ItemId { get; set; }
        public int ReceivedQuantity { get; set; }

        [StringLength(300)]
        public string? DiscrepancyReason { get; set; }
    }

    public class ReceiveTransferInputViewModel
    {
        public int OrderId { get; set; }
        public List<ReceiveItemInputViewModel> Items { get; set; } = new();
    }

    public class TransferDetailsViewModel
    {
        public TransferOrder Order { get; set; } = null!;
        public bool CanSubmit { get; set; }
        public bool CanApproveOrReject { get; set; }
        public bool CanCancel { get; set; }
        public bool CanShip { get; set; }
        public bool CanReceive { get; set; }

        public List<DocumentStatusLog> StatusLogs { get; set; } = new();
    }
}
