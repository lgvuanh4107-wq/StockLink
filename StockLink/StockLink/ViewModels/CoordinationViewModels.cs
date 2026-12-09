using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public class CoordinationDonorRowViewModel
    {
        public int FromFacilityId { get; set; }
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public FacilityType FacilityType { get; set; }
        public string Province { get; set; } = string.Empty;
        public decimal TransitDays { get; set; }
        public int AvailableStock { get; set; }
        public int ProtectedMinStock { get; set; }
        public int TransferableSurplus { get; set; }
        public int SuggestedQty { get; set; }
        public int TransferQuantity { get; set; }
    }

    public class CoordinationDispatchInput
    {
        public int TargetFacilityId { get; set; }
        public int ProductId { get; set; }
        public bool IsUrgent { get; set; }
        public string? Reason { get; set; }
        public List<CoordinationDonorInput> Donors { get; set; } = new();
    }

    public class CoordinationDonorInput
    {
        public int FromFacilityId { get; set; }
        public int TransferQuantity { get; set; }
    }

    public class CoordinationViewModel
    {
        public List<FacilityProductAnalyticsDto> Shortages { get; set; } = new();
        public FacilityProductAnalyticsDto? Selected { get; set; }

        public int InTransitOrApprovedQty { get; set; }
        public int NetShortageToTarget { get; set; }
        public int MinimumSafetyGap { get; set; }
        public int TotalSuggestedQty => Donors.Sum(d => d.SuggestedQty);
        public int TotalTransferableSurplus => Donors.Sum(d => d.TransferableSurplus);

        public List<CoordinationDonorRowViewModel> Donors { get; set; } = new();

        public bool IsUrgent { get; set; }
        public string Reason { get; set; } = "Urgent replenishment due to demand surge / low stock";
    }
}
