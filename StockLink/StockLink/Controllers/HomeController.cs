using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models.Enums;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class HomeController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IInventoryAnalyticsService _analyticsService;

        public HomeController(
            AppDbContext context,
            ICurrentUserService currentUser,
            IInventoryAnalyticsService analyticsService)
        {
            _context = context;
            _currentUser = currentUser;
            _analyticsService = analyticsService;
        }

        public async Task<IActionResult> Index()
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

            // C. SystemAdmin Dashboard
            if (_currentUser.IsSystemAdmin)
            {
                var adminVm = new DashboardViewModel
                {
                    Mode = DashboardViewMode.SystemAdmin,
                    Today = today,
                    TotalUsersCount = await _context.Users.CountAsync(),
                    ActiveUsersCount = await _context.Users.CountAsync(u => u.IsActive),
                    ActiveFacilitiesCount = await _context.Facilities.CountAsync(f => f.IsActive),
                    ActiveProductsCount = await _context.Products.CountAsync(p => p.IsActive),
                    RecentAuditLogs = await _context.AuditLogs
                        .AsNoTracking()
                        .Include(a => a.User)
                        .OrderByDescending(a => a.CreatedAt)
                        .ThenByDescending(a => a.Id)
                        .Take(15)
                        .ToListAsync()
                };

                return View(adminVm);
            }

            // B. Facility-Scoped Dashboard (FacilityManager & WarehouseStaff)
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                var facilityId = _currentUser.FacilityId.Value;
                var facilityAnalytics = await _analyticsService.GetFacilityProductAnalyticsAsync(facilityId: facilityId);

                var facilityLots = await _context.StockLots
                    .AsNoTracking()
                    .Include(sl => sl.Batch)
                        .ThenInclude(b => b!.Product)
                    .Where(sl => sl.FacilityId == facilityId && sl.QuantityOnHand > 0 && sl.Batch != null && sl.Batch.Product != null)
                    .ToListAsync();

                var expiredLotsCount = 0;
                var nearExpiryLotsCount = 0;
                var expiringAlertRows = new List<ExpiringLotAlertRowViewModel>();

                foreach (var lot in facilityLots)
                {
                    var batch = lot.Batch!;
                    var product = batch.Product!;
                    var remDays = batch.ExpiryDate.DayNumber - today.DayNumber;
                    var isExpired = remDays < 0;
                    var isNear = !isExpired && remDays <= product.ExpiryWarningDays;

                    if (isExpired)
                    {
                        expiredLotsCount++;
                    }
                    else if (isNear)
                    {
                        nearExpiryLotsCount++;
                    }

                    if (isExpired || isNear)
                    {
                        expiringAlertRows.Add(new ExpiringLotAlertRowViewModel
                        {
                            StockLotId = lot.Id,
                            ProductCode = product.Code,
                            ProductName = product.Name,
                            Unit = product.Unit,
                            BatchNumber = batch.BatchNumber,
                            ExpiryDate = batch.ExpiryDate,
                            RemainingDays = remDays,
                            IsExpired = isExpired,
                            QuantityOnHand = lot.QuantityOnHand,
                            QuantityAvailable = lot.QuantityOnHand - lot.QuantityReserved,
                            StockValue = lot.QuantityOnHand * batch.UnitCost
                        });
                    }
                }

                var pendingDocs = await LoadPendingDocumentsAsync(facilityId);
                var incomingTransfers = await _context.TransferOrders
                    .CountAsync(t =>
                        t.ToFacilityId == facilityId &&
                        (t.Status == TransferOrderStatus.Approved || t.Status == TransferOrderStatus.InTransit));

                var facilityAlerts = facilityAnalytics
                    .Where(a =>
                        a.Status == StockHealthStatus.OutOfStock ||
                        a.Status == StockHealthStatus.CriticalLow ||
                        a.Status == StockHealthStatus.LowStock)
                    .OrderBy(a => a.Status)
                    .ThenBy(a => a.DaysOfSupply ?? 0m)
                    .ThenBy(a => a.ProductCode)
                    .ToList();

                var facilityVm = new DashboardViewModel
                {
                    Mode = DashboardViewMode.FacilityScoped,
                    Today = today,
                    TotalStockValue = facilityAnalytics.Sum(a => a.StockValue),
                    CriticalOrOutAlertsCount = facilityAnalytics.Count(a =>
                        a.Status == StockHealthStatus.OutOfStock || a.Status == StockHealthStatus.CriticalLow),
                    LowStockAlertsCount = facilityAnalytics.Count(a => a.Status == StockHealthStatus.LowStock),
                    NearExpiryLotsCount = nearExpiryLotsCount,
                    ExpiredLotsCount = expiredLotsCount,
                    PendingApprovalsCount = pendingDocs.totalCount,
                    IncomingTransfersCount = incomingTransfers,
                    StockAlerts = facilityAlerts,
                    ExpiringLots = expiringAlertRows
                        .OrderBy(l => l.ExpiryDate)
                        .ThenBy(l => l.ProductCode)
                        .Take(10)
                        .ToList(),
                    PendingDocuments = pendingDocs.recentRows
                };

                return View(facilityVm);
            }

            // A. Chain-Wide Dashboard (SupplyChainManager & Accountant)
            var chainAnalytics = await _analyticsService.GetFacilityProductAnalyticsAsync();
            var activeFacilities = await _context.Facilities
                .AsNoTracking()
                .Where(f => f.IsActive)
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .ToListAsync();

            var activeFacilityIds = activeFacilities.Select(f => f.Id).ToList();
            var allNonZeroLots = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl => activeFacilityIds.Contains(sl.FacilityId) && sl.QuantityOnHand > 0 && sl.Batch != null && sl.Batch.Product != null)
                .ToListAsync();

            var lotExpiryByFacility = new Dictionary<int, (int NearCount, int ExpiredCount)>();
            var chainNearLots = 0;
            var chainExpiredLots = 0;

            foreach (var lot in allNonZeroLots)
            {
                var remDays = lot.Batch!.ExpiryDate.DayNumber - today.DayNumber;
                var isExpired = remDays < 0;
                var isNear = !isExpired && remDays <= lot.Batch.Product!.ExpiryWarningDays;

                if (!isExpired && !isNear)
                {
                    continue;
                }

                lotExpiryByFacility.TryGetValue(lot.FacilityId, out var counts);
                if (isExpired)
                {
                    counts.ExpiredCount++;
                    chainExpiredLots++;
                }
                else
                {
                    counts.NearCount++;
                    chainNearLots++;
                }
                lotExpiryByFacility[lot.FacilityId] = counts;
            }

            var analyticsByFacility = chainAnalytics
                .GroupBy(a => a.FacilityId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var facilitySummaries = new List<FacilityHealthSummaryViewModel>(activeFacilities.Count);
            foreach (var f in activeFacilities)
            {
                analyticsByFacility.TryGetValue(f.Id, out var fRows);
                fRows ??= new List<FacilityProductAnalyticsDto>();
                lotExpiryByFacility.TryGetValue(f.Id, out var fLotCounts);

                facilitySummaries.Add(new FacilityHealthSummaryViewModel
                {
                    FacilityId = f.Id,
                    Code = f.Code,
                    Name = f.Name,
                    Type = f.Type,
                    Region = f.Region,
                    TotalStockValue = fRows.Sum(r => r.StockValue),
                    CriticalAndOutCount = fRows.Count(r =>
                        r.Status == StockHealthStatus.OutOfStock || r.Status == StockHealthStatus.CriticalLow),
                    LowStockCount = fRows.Count(r => r.Status == StockHealthStatus.LowStock),
                    NearExpiryLotsCount = fLotCounts.NearCount,
                    ExpiredLotsCount = fLotCounts.ExpiredCount
                });
            }

            var chainAlerts = chainAnalytics
                .Where(a =>
                    a.Status == StockHealthStatus.OutOfStock ||
                    a.Status == StockHealthStatus.CriticalLow ||
                    a.Status == StockHealthStatus.LowStock)
                .OrderBy(a => a.Status)
                .ThenBy(a => a.DaysOfSupply ?? 0m)
                .ThenBy(a => a.FacilityCode)
                .ThenBy(a => a.ProductCode)
                .ToList();

            var chainPending = await LoadPendingDocumentsAsync(scopedFacilityId: null);

            var chainVm = new DashboardViewModel
            {
                Mode = DashboardViewMode.ChainWide,
                Today = today,
                TotalStockValue = chainAnalytics.Sum(a => a.StockValue),
                ActiveFacilitiesCount = activeFacilities.Count,
                CriticalOrOutAlertsCount = chainAnalytics.Count(a =>
                    a.Status == StockHealthStatus.OutOfStock || a.Status == StockHealthStatus.CriticalLow),
                LowStockAlertsCount = chainAnalytics.Count(a => a.Status == StockHealthStatus.LowStock),
                NearExpiryLotsCount = chainNearLots,
                ExpiredLotsCount = chainExpiredLots,
                PendingApprovalsCount = chainPending.totalCount,
                StockAlerts = chainAlerts,
                FacilitySummaries = facilitySummaries,
                PendingDocuments = chainPending.recentRows
            };

            return View(chainVm);
        }

        private async Task<(int totalCount, List<PendingDocumentRowViewModel> recentRows)> LoadPendingDocumentsAsync(int? scopedFacilityId)
        {
            var receiptsQuery = _context.StockReceipts
                .AsNoTracking()
                .Where(r => r.Status == DocumentStatus.PendingApproval);
            var issuesQuery = _context.StockIssues
                .AsNoTracking()
                .Where(i => i.Status == DocumentStatus.PendingApproval);
            var transfersQuery = _context.TransferOrders
                .AsNoTracking()
                .Where(t => t.Status == TransferOrderStatus.PendingApproval);
            var stocktakesQuery = _context.Stocktakes
                .AsNoTracking()
                .Where(s => s.Status == DocumentStatus.PendingApproval);

            if (scopedFacilityId.HasValue)
            {
                var fid = scopedFacilityId.Value;
                receiptsQuery = receiptsQuery.Where(r => r.FacilityId == fid);
                issuesQuery = issuesQuery.Where(i => i.FacilityId == fid);
                transfersQuery = transfersQuery.Where(t => t.FromFacilityId == fid || t.ToFacilityId == fid);
                stocktakesQuery = stocktakesQuery.Where(s => s.FacilityId == fid);
            }

            var totalCount =
                await receiptsQuery.CountAsync() +
                await issuesQuery.CountAsync() +
                await transfersQuery.CountAsync() +
                await stocktakesQuery.CountAsync();

            var pendingReceipts = await receiptsQuery
                .OrderByDescending(r => r.CreatedAt)
                .Take(10)
                .Select(r => new PendingDocumentRowViewModel
                {
                    DocumentType = "Goods Receipt",
                    ControllerName = "Receipts",
                    DocumentId = r.Id,
                    Code = r.Code,
                    FacilityCode = r.Facility != null ? r.Facility.Code : string.Empty,
                    Summary = r.Supplier != null ? $"Supplier: {r.Supplier.Name}" : "Supplier receipt",
                    CreatedByName = r.CreatedBy != null ? r.CreatedBy.FullName : string.Empty,
                    CreatedAt = r.CreatedAt
                })
                .ToListAsync();

            var pendingIssues = await issuesQuery
                .OrderByDescending(i => i.CreatedAt)
                .Take(10)
                .Select(i => new PendingDocumentRowViewModel
                {
                    DocumentType = $"Issue ({i.IssueType})",
                    ControllerName = "Issues",
                    DocumentId = i.Id,
                    Code = i.Code,
                    FacilityCode = i.Facility != null ? i.Facility.Code : string.Empty,
                    Summary = $"{i.TotalValue:N0} VND — {i.Reason}",
                    CreatedByName = i.CreatedBy != null ? i.CreatedBy.FullName : string.Empty,
                    CreatedAt = i.CreatedAt
                })
                .ToListAsync();

            var pendingTransfers = await transfersQuery
                .OrderByDescending(t => t.CreatedAt)
                .Take(10)
                .Select(t => new PendingDocumentRowViewModel
                {
                    DocumentType = t.IsUrgent ? "Urgent Transfer" : "Transfer Order",
                    ControllerName = "Transfers",
                    DocumentId = t.Id,
                    Code = t.Code,
                    FacilityCode = $"{(t.FromFacility != null ? t.FromFacility.Code : "?")} -> {(t.ToFacility != null ? t.ToFacility.Code : "?")}",
                    Summary = t.Reason ?? "Inter-facility transfer",
                    CreatedByName = t.CreatedBy != null ? t.CreatedBy.FullName : string.Empty,
                    CreatedAt = t.CreatedAt
                })
                .ToListAsync();

            var pendingStocktakes = await stocktakesQuery
                .OrderByDescending(s => s.CreatedAt)
                .Take(10)
                .Select(s => new PendingDocumentRowViewModel
                {
                    DocumentType = "Stocktake",
                    ControllerName = "Stocktakes",
                    DocumentId = s.Id,
                    Code = s.Code,
                    FacilityCode = s.Facility != null ? s.Facility.Code : string.Empty,
                    Summary = s.Note ?? "Physical inventory count",
                    CreatedByName = s.CreatedBy != null ? s.CreatedBy.FullName : string.Empty,
                    CreatedAt = s.CreatedAt
                })
                .ToListAsync();

            var combined = pendingReceipts
                .Concat(pendingIssues)
                .Concat(pendingTransfers)
                .Concat(pendingStocktakes)
                .OrderByDescending(d => d.CreatedAt)
                .Take(12)
                .ToList();

            return (totalCount, combined);
        }
    }
}
