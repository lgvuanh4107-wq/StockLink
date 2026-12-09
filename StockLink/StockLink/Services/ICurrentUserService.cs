using StockLink.Models.Enums;

namespace StockLink.Services
{
    public interface ICurrentUserService
    {
        bool IsAuthenticated { get; }
        string? UserId { get; }
        string FullName { get; }
        string Role { get; }
        int? FacilityId { get; }
        FacilityType? FacilityType { get; }
        string? FacilityName { get; }

        bool IsChainWideRole { get; }
        bool IsSystemAdmin { get; }
        bool IsSupplyChainManager { get; }
        bool IsFacilityManager { get; }
        bool IsWarehouseStaff { get; }
        bool IsAccountant { get; }
    }
}
