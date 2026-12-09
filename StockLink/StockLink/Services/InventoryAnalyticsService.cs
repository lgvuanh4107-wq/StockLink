using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models.Enums;
using StockLink.ViewModels;

namespace StockLink.Services
{
    public class InventoryAnalyticsService : IInventoryAnalyticsService
    {
        private readonly AppDbContext _context;

        public InventoryAnalyticsService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<List<FacilityProductAnalyticsDto>> GetFacilityProductAnalyticsAsync(
            int? facilityId = null,
            int? productId = null)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var utcStart3d = DateTime.SpecifyKind(today.AddDays(-3).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc).AddHours(-7);
            var utcStart7d = DateTime.SpecifyKind(today.AddDays(-7).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc).AddHours(-7);

            // 1. Load configurable parameters from SystemSettings
            var settingKeys = new[] { "SafetyStockDays", "ReplenishmentCycleDays", "SameRegionTransitDays" };
            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => settingKeys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            decimal ParseSetting(string key, decimal fallback) =>
                settings.TryGetValue(key, out var raw) &&
                decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var val) &&
                val > 0m
                    ? val
                    : fallback;

            var safetyStockDays = ParseSetting("SafetyStockDays", 2.0m);
            var replenishmentCycleDays = ParseSetting("ReplenishmentCycleDays", 3.0m);
            var sameRegionTransitDays = ParseSetting("SameRegionTransitDays", 1.0m);

            // 2. Load active facilities (plus all active DCs for regional transit lookup) and active products
            var allActiveFacilities = await _context.Facilities
                .AsNoTracking()
                .Where(f => f.IsActive)
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .ToListAsync();

            var targetFacilities = facilityId.HasValue
                ? allActiveFacilities.Where(f => f.Id == facilityId.Value).ToList()
                : allActiveFacilities;

            if (targetFacilities.Count == 0)
            {
                return new List<FacilityProductAnalyticsDto>();
            }

            var productsQuery = _context.Products
                .AsNoTracking()
                .Include(p => p.Category)
                .Where(p => p.IsActive);

            if (productId.HasValue)
            {
                productsQuery = productsQuery.Where(p => p.Id == productId.Value);
            }

            var targetProducts = await productsQuery
                .OrderBy(p => p.Code)
                .ToListAsync();

            if (targetProducts.Count == 0)
            {
                return new List<FacilityProductAnalyticsDto>();
            }

            var targetFacilityIds = targetFacilities.Select(f => f.Id).ToList();
            var targetProductIds = targetProducts.Select(p => p.Id).ToList();

            // 3. Batch-load StockLots, FacilityProductSettings, and TransitTimes
            var stockLots = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                .Where(sl =>
                    targetFacilityIds.Contains(sl.FacilityId) &&
                    sl.Batch != null &&
                    targetProductIds.Contains(sl.Batch.ProductId))
                .ToListAsync();

            var lotsByPair = stockLots
                .GroupBy(sl => (sl.FacilityId, sl.Batch!.ProductId))
                .ToDictionary(g => g.Key, g => g.ToList());

            var overrides = await _context.FacilityProductSettings
                .AsNoTracking()
                .Where(s => targetFacilityIds.Contains(s.FacilityId) && targetProductIds.Contains(s.ProductId))
                .ToDictionaryAsync(s => (s.FacilityId, s.ProductId));

            var dcsByRegion = allActiveFacilities
                .Where(f => f.Type == FacilityType.DistributionCenter)
                .GroupBy(f => f.Region)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToHashSet());

            var transitTimes = await _context.TransitTimes
                .AsNoTracking()
                .Where(t => targetFacilityIds.Contains(t.ToFacilityId))
                .ToListAsync();

            // 4. Batch-load 7-day & 3-day Supermarket Sales and DC Outbound Transfers
            var supermarketIds = targetFacilities
                .Where(f => f.Type == FacilityType.Supermarket)
                .Select(f => f.Id)
                .ToList();

            var salesByPair = new Dictionary<(int FacilityId, int ProductId), (int Total7d, int Total3d)>();
            if (supermarketIds.Count > 0)
            {
                var saleLines = await _context.StockIssueItems
                    .AsNoTracking()
                    .Where(item =>
                        targetProductIds.Contains(item.ProductId) &&
                        item.StockIssue != null &&
                        supermarketIds.Contains(item.StockIssue.FacilityId) &&
                        item.StockIssue.IssueType == IssueType.DailySale &&
                        item.StockIssue.Status == DocumentStatus.Completed &&
                        item.StockIssue.CreatedAt >= utcStart7d)
                    .Select(item => new
                    {
                        item.StockIssue!.FacilityId,
                        item.ProductId,
                        item.Quantity,
                        item.StockIssue.CreatedAt
                    })
                    .ToListAsync();

                foreach (var grp in saleLines.GroupBy(x => (x.FacilityId, x.ProductId)))
                {
                    var sum7 = grp.Sum(x => x.Quantity);
                    var sum3 = grp.Where(x => x.CreatedAt >= utcStart3d).Sum(x => x.Quantity);
                    salesByPair[grp.Key] = (sum7, sum3);
                }
            }

            var dcIds = targetFacilities
                .Where(f => f.Type == FacilityType.DistributionCenter)
                .Select(f => f.Id)
                .ToList();

            var dcOutboundByPair = new Dictionary<(int FacilityId, int ProductId), (int Total7d, int Total3d)>();
            if (dcIds.Count > 0)
            {
                var transferOutLines = await _context.StockMovements
                    .AsNoTracking()
                    .Where(m =>
                        dcIds.Contains(m.FacilityId) &&
                        targetProductIds.Contains(m.ProductId) &&
                        m.MovementType == MovementType.TransferOut &&
                        m.CreatedAt >= utcStart7d)
                    .Select(m => new
                    {
                        m.FacilityId,
                        m.ProductId,
                        m.QuantityChange,
                        m.CreatedAt
                    })
                    .ToListAsync();

                foreach (var grp in transferOutLines.GroupBy(x => (x.FacilityId, x.ProductId)))
                {
                    var sum7 = grp.Sum(x => Math.Abs(x.QuantityChange));
                    var sum3 = grp.Where(x => x.CreatedAt >= utcStart3d).Sum(x => Math.Abs(x.QuantityChange));
                    dcOutboundByPair[grp.Key] = (sum7, sum3);
                }
            }

            // 5. Compute analytics per storage-compatible (Facility, Product) pair
            var results = new List<FacilityProductAnalyticsDto>(targetFacilities.Count * targetProducts.Count);

            foreach (var facility in targetFacilities)
            {
                decimal facilityLeadTimeDays;
                if (facility.Type == FacilityType.DistributionCenter)
                {
                    facilityLeadTimeDays = 2.0m;
                }
                else
                {
                    decimal? minTransitFromSameRegionDc = null;
                    if (dcsByRegion.TryGetValue(facility.Region, out var regionalDcIds) && regionalDcIds.Count > 0)
                    {
                        var matchingTransits = transitTimes
                            .Where(t => t.ToFacilityId == facility.Id && regionalDcIds.Contains(t.FromFacilityId))
                            .Select(t => t.TransitDays)
                            .ToList();

                        if (matchingTransits.Count > 0)
                        {
                            minTransitFromSameRegionDc = matchingTransits.Min();
                        }
                    }

                    facilityLeadTimeDays = minTransitFromSameRegionDc ?? sameRegionTransitDays;
                }

                foreach (var product in targetProducts)
                {
                    var pairKey = (facility.Id, product.Id);
                    var hasLots = lotsByPair.TryGetValue(pairKey, out var pairLots) && pairLots.Count > 0;

                    // Skip pairs where the facility physically lacks required cold-chain storage (unless lots exist)
                    if (!hasLots)
                    {
                        if ((product.StorageType == StorageType.Frozen && !facility.HasFrozenStorage) ||
                            (product.StorageType == StorageType.Chilled && !facility.HasChilledStorage))
                        {
                            continue;
                        }
                    }

                    var availableStock = 0;
                    var onHandStock = 0;
                    var reservedStock = 0;
                    var expiredStock = 0;
                    var nearExpiryStock = 0;
                    var stockValue = 0m;

                    if (pairLots != null)
                    {
                        foreach (var lot in pairLots)
                        {
                            var batch = lot.Batch!;
                            if (batch.ExpiryDate < today)
                            {
                                expiredStock += lot.QuantityOnHand;
                            }
                            else
                            {
                                var avail = lot.QuantityOnHand - lot.QuantityReserved;
                                onHandStock += lot.QuantityOnHand;
                                reservedStock += lot.QuantityReserved;
                                availableStock += avail;
                                stockValue += lot.QuantityOnHand * batch.UnitCost;

                                var daysLeft = batch.ExpiryDate.DayNumber - today.DayNumber;
                                if (daysLeft <= product.ExpiryWarningDays)
                                {
                                    nearExpiryStock += avail;
                                }
                            }
                        }
                    }

                    int total7d = 0;
                    int total3d = 0;
                    if (facility.Type == FacilityType.Supermarket)
                    {
                        if (salesByPair.TryGetValue(pairKey, out var s))
                        {
                            total7d = s.Total7d;
                            total3d = s.Total3d;
                        }
                    }
                    else
                    {
                        if (dcOutboundByPair.TryGetValue(pairKey, out var d))
                        {
                            total7d = d.Total7d;
                            total3d = d.Total3d;
                        }
                    }

                    var avg7d = total7d / 7.0m;
                    var avg3d = total3d / 3.0m;
                    var effectiveDailyDemand = Math.Max(avg7d, avg3d);

                    var defaultMinStock = effectiveDailyDemand > 0m
                        ? (int)Math.Ceiling(effectiveDailyDemand * (facilityLeadTimeDays + safetyStockDays))
                        : 0;

                    var defaultTargetStock = effectiveDailyDemand > 0m
                        ? (int)Math.Ceiling(effectiveDailyDemand * (facilityLeadTimeDays + safetyStockDays + replenishmentCycleDays))
                        : 0;

                    overrides.TryGetValue(pairKey, out var settingOverride);
                    var minStock = settingOverride?.MinStockOverride ?? defaultMinStock;
                    var targetStock = settingOverride?.TargetStockOverride ?? defaultTargetStock;

                    decimal? daysOfSupply = effectiveDailyDemand > 0m
                        ? Math.Round(availableStock / effectiveDailyDemand, 1)
                        : null;

                    StockHealthStatus status;
                    if (availableStock <= 0)
                    {
                        status = StockHealthStatus.OutOfStock;
                    }
                    else if ((minStock > 0 && availableStock < minStock * 0.5m) ||
                             (daysOfSupply.HasValue && daysOfSupply.Value < 1.0m))
                    {
                        status = StockHealthStatus.CriticalLow;
                    }
                    else if (minStock > 0 && availableStock < minStock)
                    {
                        status = StockHealthStatus.LowStock;
                    }
                    else if ((targetStock > 0 && availableStock > targetStock * 1.5m) ||
                             (facility.Type == FacilityType.DistributionCenter && availableStock > Math.Max(targetStock * 1.5m, 100m)))
                    {
                        status = StockHealthStatus.Surplus;
                    }
                    else
                    {
                        status = StockHealthStatus.Optimal;
                    }

                    results.Add(new FacilityProductAnalyticsDto
                    {
                        FacilityId = facility.Id,
                        FacilityCode = facility.Code,
                        FacilityName = facility.Name,
                        FacilityType = facility.Type,
                        Province = facility.Province,
                        Region = facility.Region,
                        ProductId = product.Id,
                        ProductCode = product.Code,
                        ProductName = product.Name,
                        CategoryName = product.Category?.Name ?? string.Empty,
                        Unit = product.Unit,
                        StorageType = product.StorageType,
                        ReferenceCost = product.ReferenceCost,
                        AvailableStock = Math.Max(0, availableStock),
                        OnHandStock = onHandStock,
                        ReservedStock = reservedStock,
                        ExpiredStock = expiredStock,
                        NearExpiryStock = Math.Max(0, nearExpiryStock),
                        StockValue = stockValue,
                        AvgDailySales7d = Math.Round(avg7d, 2),
                        AvgDailySales3d = Math.Round(avg3d, 2),
                        EffectiveDailyDemand = Math.Round(effectiveDailyDemand, 2),
                        LeadTimeDays = facilityLeadTimeDays,
                        MinStock = minStock,
                        TargetStock = targetStock,
                        DaysOfSupply = daysOfSupply,
                        Status = status
                    });
                }
            }

            return results;
        }
    }
}
