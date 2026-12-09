using StockLink.ViewModels;

namespace StockLink.Services
{
    public interface IInventoryAnalyticsService
    {
        Task<List<FacilityProductAnalyticsDto>> GetFacilityProductAnalyticsAsync(
            int? facilityId = null,
            int? productId = null);
    }
}
