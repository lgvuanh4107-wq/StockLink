using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.ViewModels
{
    public class AuditLogsIndexViewModel
    {
        public string ActiveTab { get; set; } = "audit";

        // Tab 1: System Audit Logs filters
        public string? SelectedEntityName { get; set; }
        public string? AuditSearch { get; set; }
        public List<AuditLog> AuditLogs { get; set; } = new();

        // Tab 2: Global Stock Card Ledger filters
        public int? SelectedFacilityId { get; set; }
        public MovementType? SelectedMovementType { get; set; }
        public string? MovementSearch { get; set; }
        public List<StockMovement> StockMovements { get; set; } = new();
    }
}
