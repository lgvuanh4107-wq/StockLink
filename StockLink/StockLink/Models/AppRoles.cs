namespace StockLink.Models
{
    public static class AppRoles
    {
        // 1. System Administrator — accounts & settings only, no operational documents
        public const string SystemAdmin = "SystemAdmin";

        // 2. Supply Chain Manager — chain-wide coordination, urgent transfers, high-value approvals
        public const string SupplyChainManager = "SupplyChainManager";

        // 3. Facility Manager — manages their assigned Distribution Center or Supermarket
        public const string FacilityManager = "FacilityManager";

        // 4. Warehouse Staff — executes receipts, picking, shipping, receiving, sales recording at their assigned facility
        public const string WarehouseStaff = "WarehouseStaff";

        // 5. Accountant / Auditor — chain-wide read-only access + audit logs
        public const string Accountant = "Accountant";

        public static readonly string[] All =
        {
            SystemAdmin,
            SupplyChainManager,
            FacilityManager,
            WarehouseStaff,
            Accountant
        };
    }
}
