using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public enum DashboardViewMode
    {
        ChainWide = 0,
        FacilityScoped = 1,
        SystemAdmin = 2
    }

    public class FacilityHealthSummaryViewModel
    {
        public int FacilityId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public FacilityType Type { get; set; }
        public Region Region { get; set; }
        public decimal TotalStockValue { get; set; }
        public int CriticalAndOutCount { get; set; }
        public int LowStockCount { get; set; }
        public int NearExpiryLotsCount { get; set; }
        public int ExpiredLotsCount { get; set; }
    }

    public class PendingDocumentRowViewModel
    {
        public string DocumentType { get; set; } = string.Empty;
        public string ControllerName { get; set; } = string.Empty;
        public int DocumentId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string FacilityCode { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string CreatedByName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class ExpiringLotAlertRowViewModel
    {
        public int StockLotId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string BatchNumber { get; set; } = string.Empty;
        public DateOnly ExpiryDate { get; set; }
        public int RemainingDays { get; set; }
        public bool IsExpired { get; set; }
        public int QuantityOnHand { get; set; }
        public int QuantityAvailable { get; set; }
        public decimal StockValue { get; set; }
    }

    public class DashboardViewModel
    {
        public DashboardViewMode Mode { get; set; }
        public DateOnly Today { get; set; }

        // Operational / Chain-Wide & Facility KPIs
        public decimal TotalStockValue { get; set; }
        public int ActiveFacilitiesCount { get; set; }
        public int CriticalOrOutAlertsCount { get; set; }
        public int LowStockAlertsCount { get; set; }
        public int NearExpiryLotsCount { get; set; }
        public int ExpiredLotsCount { get; set; }
        public int PendingApprovalsCount { get; set; }
        public int IncomingTransfersCount { get; set; }

        // Operational Tables
        public List<FacilityProductAnalyticsDto> StockAlerts { get; set; } = new();
        public List<FacilityHealthSummaryViewModel> FacilitySummaries { get; set; } = new();
        public List<PendingDocumentRowViewModel> PendingDocuments { get; set; } = new();
        public List<ExpiringLotAlertRowViewModel> ExpiringLots { get; set; } = new();

        // SystemAdmin KPIs & Audit Logs
        public int TotalUsersCount { get; set; }
        public int ActiveUsersCount { get; set; }
        public int ActiveProductsCount { get; set; }
        public List<AuditLog> RecentAuditLogs { get; set; } = new();
    }
}
