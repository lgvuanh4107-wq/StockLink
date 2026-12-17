using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/notifications")]
    public class NotificationsApiController : ControllerBase
    {
        private const int ChainWideMaxItems = 15;
        private const int FacilityMaxItems = 20;
        private const int RecentUpdatesDays = 14;

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IInventoryAnalyticsService _analyticsService;
        private readonly UserManager<ApplicationUser> _userManager;

        public NotificationsApiController(
            AppDbContext context,
            ICurrentUserService currentUser,
            IInventoryAnalyticsService analyticsService,
            UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _currentUser = currentUser;
            _analyticsService = analyticsService;
            _userManager = userManager;
        }

        [HttpGet]
        [ProducesResponseType(typeof(NotificationsResponseDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetNotifications()
        {
            if (!_currentUser.IsAuthenticated)
            {
                return Unauthorized();
            }

            var nowUtc = DateTime.UtcNow;
            var today = DateOnly.FromDateTime(nowUtc.AddHours(7));

            List<NotificationItemDto> items;

            if (_currentUser.IsChainWideRole)
            {
                items = await BuildChainWideNotificationsAsync(today, nowUtc);
            }
            else if (_currentUser.IsFacilityManager)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                items = await BuildFacilityManagerNotificationsAsync(_currentUser.FacilityId.Value, today, nowUtc);
            }
            else if (_currentUser.IsWarehouseStaff)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                items = await BuildWarehouseStaffNotificationsAsync(_currentUser.FacilityId.Value, nowUtc);
            }
            else
            {
                return Forbid();
            }

            return Ok(new NotificationsResponseDto
            {
                Items = items,
                GeneratedAt = FormatVietnamTimestamp(nowUtc)
            });
        }

        private async Task<List<NotificationItemDto>> BuildFacilityManagerNotificationsAsync(
            int facilityId,
            DateOnly today,
            DateTime nowUtc)
        {
            var thresholds = await LoadApprovalThresholdsAsync();
            var approvals = new List<(DateTime SortTime, NotificationItemDto Dto)>();

            // 1. Pending Goods Receipts awaiting approval (DC facilities)
            if (_currentUser.FacilityType == FacilityType.DistributionCenter)
            {
                var pendingReceipts = await _context.StockReceipts
                    .AsNoTracking()
                    .Include(r => r.Facility)
                    .Include(r => r.Supplier)
                    .Include(r => r.CreatedBy)
                    .Include(r => r.Items)
                    .Where(r => r.FacilityId == facilityId && r.Status == DocumentStatus.PendingApproval)
                    .OrderByDescending(r => r.CreatedAt)
                    .Take(10)
                    .ToListAsync();

                foreach (var r in pendingReceipts)
                {
                    var totalValue = r.Items.Sum(i => i.Quantity * i.UnitCost);
                    var hasException = HasShelfLifeException(r.Items, today, thresholds.MinReceiptShelfLifeRatio, thresholds.ExceptionReceiptShelfLifeRatio);
                    var facilityLabel = FormatFacilityLabel(r.Facility);
                    var creator = string.IsNullOrWhiteSpace(r.CreatedBy?.FullName) ? "Warehouse Staff" : r.CreatedBy.FullName;
                    var supplier = string.IsNullOrWhiteSpace(r.Supplier?.Name) ? "Supplier" : r.Supplier.Name;
                    var exceptionTag = hasException ? " • <2/3 shelf-life exception" : string.Empty;

                    approvals.Add((r.CreatedAt, new NotificationItemDto
                    {
                        Id = $"rcp-pending-{r.Id}",
                        Category = "approval",
                        Severity = "champagne",
                        Title = hasException
                            ? $"Exception Receipt {r.Code} awaiting approval"
                            : $"Receipt {r.Code} awaiting approval",
                        Description = $"Submitted by {creator} at {facilityLabel} • {supplier} • {r.Items.Count} lot(s), {totalValue:N0} VND{exceptionTag}",
                        Url = $"/Receipts/Details/{r.Id}",
                        Timestamp = FormatVietnamTimestamp(r.CreatedAt)
                    }));
                }
            }

            // 2. Pending Transfers awaiting approval involving this facility
            var pendingTransfers = await _context.TransferOrders
                .AsNoTracking()
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .Include(t => t.CreatedBy)
                .Include(t => t.Items)
                .Where(t =>
                    (t.FromFacilityId == facilityId || t.ToFacilityId == facilityId) &&
                    t.Status == TransferOrderStatus.PendingApproval)
                .OrderByDescending(t => t.IsUrgent)
                .ThenByDescending(t => t.CreatedAt)
                .Take(10)
                .ToListAsync();

            foreach (var t in pendingTransfers)
            {
                var totalUnits = t.Items.Sum(i => i.RequestedQuantity);
                var creator = string.IsNullOrWhiteSpace(t.CreatedBy?.FullName) ? "Staff" : t.CreatedBy.FullName;
                var routeLabel = $"{FormatFacilityShort(t.FromFacility)} -> {FormatFacilityShort(t.ToFacility)}";

                approvals.Add((t.CreatedAt, new NotificationItemDto
                {
                    Id = $"trf-pending-{t.Id}",
                    Category = "approval",
                    Severity = t.IsUrgent ? "danger" : "champagne",
                    Title = t.IsUrgent
                        ? $"Urgent Transfer {t.Code} awaiting approval"
                        : $"Transfer {t.Code} awaiting approval",
                    Description = $"Submitted by {creator} • {routeLabel} • {t.Items.Count} line(s), {totalUnits:N0} unit(s)",
                    Url = $"/Transfers/Details/{t.Id}",
                    Timestamp = FormatVietnamTimestamp(t.CreatedAt)
                }));
            }

            // 3. Pending Stocktakes awaiting review
            var pendingStocktakes = await _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.CreatedBy)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .Where(s => s.FacilityId == facilityId && s.Status == DocumentStatus.PendingApproval)
                .OrderByDescending(s => s.CreatedAt)
                .Take(10)
                .ToListAsync();

            var stocktakeSubmitTimes = await LoadPendingSubmitTimesAsync(
                nameof(Stocktake),
                pendingStocktakes.Select(s => s.Id).ToList());

            foreach (var s in pendingStocktakes)
            {
                var (varVal, _, varPct, nonZeroCount) = ComputeStocktakeVariance(s.Items);
                var submitTime = stocktakeSubmitTimes.TryGetValue(s.Id, out var loggedAt) ? loggedAt : s.CreatedAt;
                var creator = string.IsNullOrWhiteSpace(s.CreatedBy?.FullName) ? "Staff" : s.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(s.Facility);

                approvals.Add((submitTime, new NotificationItemDto
                {
                    Id = $"stk-pending-{s.Id}",
                    Category = "approval",
                    Severity = "champagne",
                    Title = $"Stocktake {s.Code} awaiting review",
                    Description = $"Submitted by {creator} at {facilityLabel} • {s.Items.Count} lot(s), {nonZeroCount} variance(s) ({varVal:N0} VND / {varPct:0.##}%)",
                    Url = $"/Stocktakes/Details/{s.Id}",
                    Timestamp = FormatVietnamTimestamp(submitTime)
                }));
            }

            // 4. Pending Disposals (and Return-to-Supplier issues) awaiting approval
            var pendingIssues = await _context.StockIssues
                .AsNoTracking()
                .Include(i => i.Facility)
                .Include(i => i.CreatedBy)
                .Include(i => i.Items)
                .Where(i =>
                    i.FacilityId == facilityId &&
                    i.Status == DocumentStatus.PendingApproval &&
                    i.IssueType != IssueType.DailySale)
                .OrderByDescending(i => i.CreatedAt)
                .Take(10)
                .ToListAsync();

            foreach (var i in pendingIssues)
            {
                var creator = string.IsNullOrWhiteSpace(i.CreatedBy?.FullName) ? "Staff" : i.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(i.Facility);
                var docLabel = i.IssueType == IssueType.Disposal ? "Disposal" : "Supplier Return";
                var reasonPart = string.IsNullOrWhiteSpace(i.Reason) ? string.Empty : $" — {Truncate(i.Reason, 60)}";

                approvals.Add((i.CreatedAt, new NotificationItemDto
                {
                    Id = $"iss-pending-{i.Id}",
                    Category = "approval",
                    Severity = "champagne",
                    Title = $"{docLabel} {i.Code} awaiting approval",
                    Description = $"Submitted by {creator} at {facilityLabel} • {i.Items.Count} lot(s), {i.TotalValue:N0} VND{reasonPart}",
                    Url = $"/Issues/Details/{i.Id}",
                    Timestamp = FormatVietnamTimestamp(i.CreatedAt)
                }));
            }

            var results = approvals
                .OrderByDescending(x => x.SortTime)
                .Select(x => x.Dto)
                .ToList();

            // 5. Urgent Expired Lot alerts at their facility
            var expiredLots = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Facility)
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl =>
                    sl.FacilityId == facilityId &&
                    sl.QuantityOnHand > 0 &&
                    sl.Batch != null &&
                    sl.Batch.Product != null &&
                    sl.Batch.ExpiryDate < today)
                .OrderBy(sl => sl.Batch!.ExpiryDate)
                .ThenBy(sl => sl.Batch!.Product!.Code)
                .Take(5)
                .ToListAsync();

            foreach (var lot in expiredLots)
            {
                var batch = lot.Batch!;
                var product = batch.Product!;
                var overdueDays = today.DayNumber - batch.ExpiryDate.DayNumber;
                var lotValue = lot.QuantityOnHand * batch.UnitCost;
                var facilityLabel = FormatFacilityLabel(lot.Facility);

                results.Add(new NotificationItemDto
                {
                    Id = $"alt-expired-{lot.Id}",
                    Category = "alert",
                    Severity = "danger",
                    Title = $"Expired lot {batch.BatchNumber} ({product.Code}) requires disposal",
                    Description = $"{facilityLabel} • {product.Name} • {lot.QuantityOnHand:N0} {product.Unit} ({lotValue:N0} VND), expired {overdueDays}d ago",
                    Url = $"/StockLots/Details/{lot.Id}",
                    Timestamp = FormatVietnamTimestamp(nowUtc)
                });
            }

            // 6. Urgent Out-of-Stock / Critical-Low alerts at their facility
            var analytics = await _analyticsService.GetFacilityProductAnalyticsAsync(facilityId: facilityId);
            var urgentStockAlerts = analytics
                .Where(a =>
                    a.Status == StockHealthStatus.OutOfStock ||
                    a.Status == StockHealthStatus.CriticalLow)
                .OrderBy(a => a.Status)
                .ThenBy(a => a.DaysOfSupply ?? 0m)
                .ThenByDescending(a => a.EffectiveDailyDemand)
                .ThenBy(a => a.ProductCode)
                .Take(6)
                .ToList();

            foreach (var alert in urgentStockAlerts)
            {
                var isOut = alert.Status == StockHealthStatus.OutOfStock;
                var dosPart = alert.DaysOfSupply.HasValue ? $", {alert.DaysOfSupply.Value:0.#}d supply" : string.Empty;

                results.Add(new NotificationItemDto
                {
                    Id = $"alt-stockout-{alert.FacilityId}-{alert.ProductId}",
                    Category = "alert",
                    Severity = "danger",
                    Title = isOut
                        ? $"Out of stock: {alert.ProductCode} — {alert.ProductName}"
                        : $"Critical low stock: {alert.ProductCode} — {alert.ProductName}",
                    Description = $"{alert.FacilityName} • Available: {alert.AvailableStock:N0} {alert.Unit} (Min: {alert.MinStock:N0}, Target: {alert.TargetStock:N0}{dosPart})",
                    Url = $"/StockLots?facilityId={alert.FacilityId}&search={Uri.EscapeDataString(alert.ProductCode)}&includeZeroStock=true",
                    Timestamp = FormatVietnamTimestamp(nowUtc)
                });
            }

            return results.Take(FacilityMaxItems).ToList();
        }

        private async Task<List<NotificationItemDto>> BuildWarehouseStaffNotificationsAsync(
            int facilityId,
            DateTime nowUtc)
        {
            var results = new List<NotificationItemDto>();

            // 1. Inbound Shipped (InTransit) Transfers arriving at their facility (ready to scan & receive)
            var inboundTransfers = await _context.TransferOrders
                .AsNoTracking()
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .Include(t => t.ShippedBy)
                .Include(t => t.CreatedBy)
                .Include(t => t.Items)
                .Where(t =>
                    t.ToFacilityId == facilityId &&
                    t.Status == TransferOrderStatus.InTransit)
                .OrderByDescending(t => t.IsUrgent)
                .ThenByDescending(t => t.ShippedAt ?? t.CreatedAt)
                .Take(10)
                .ToListAsync();

            foreach (var t in inboundTransfers)
            {
                var shippedTime = t.ShippedAt ?? t.ApprovedAt ?? t.CreatedAt;
                var totalShipped = t.Items.Sum(i => i.ShippedQuantity ?? i.RequestedQuantity);
                var shipper = !string.IsNullOrWhiteSpace(t.ShippedBy?.FullName)
                    ? t.ShippedBy.FullName
                    : (!string.IsNullOrWhiteSpace(t.CreatedBy?.FullName) ? t.CreatedBy.FullName : "Origin Staff");
                var fromLabel = FormatFacilityLabel(t.FromFacility);
                var toLabel = FormatFacilityLabel(t.ToFacility);

                results.Add(new NotificationItemDto
                {
                    Id = $"trf-shipped-{t.Id}",
                    Category = "inbound",
                    Severity = t.IsUrgent ? "champagne" : "info",
                    Title = t.IsUrgent
                        ? $"Urgent Transfer {t.Code} arriving — scan & receive"
                        : $"Inbound Transfer {t.Code} ready to scan & receive",
                    Description = $"Shipped by {shipper} from {fromLabel} to {toLabel} • {t.Items.Count} lot(s), {totalShipped:N0} unit(s) in transit",
                    Url = $"/Transfers/Details/{t.Id}",
                    Timestamp = FormatVietnamTimestamp(shippedTime)
                });
            }

            // 2. In-Progress (Draft) Stocktakes to count at their facility
            var openStocktakes = await _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.CreatedBy)
                .Include(s => s.Items)
                .Where(s =>
                    s.FacilityId == facilityId &&
                    s.Status == DocumentStatus.Draft)
                .OrderByDescending(s => s.CreatedById == _currentUser.UserId)
                .ThenByDescending(s => s.CreatedAt)
                .Take(8)
                .ToListAsync();

            foreach (var s in openStocktakes)
            {
                var isOwnCountSheet = s.CreatedById == _currentUser.UserId;
                var creator = string.IsNullOrWhiteSpace(s.CreatedBy?.FullName) ? "Staff" : s.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(s.Facility);
                var categoryScope = s.Category?.Name ?? "All Categories";

                results.Add(new NotificationItemDto
                {
                    Id = $"stk-count-{s.Id}",
                    Category = "task",
                    Severity = "info",
                    Title = $"Stocktake {s.Code} in progress — count required",
                    Description = $"Created by {creator} at {facilityLabel} • Scope: {categoryScope} • {s.Items.Count} lot(s) to count",
                    Url = isOwnCountSheet
                        ? $"/Stocktakes/EditCount/{s.Id}"
                        : $"/Stocktakes/Details/{s.Id}",
                    Timestamp = FormatVietnamTimestamp(s.CreatedAt)
                });
            }

            // 3. Receipts and Disposals at their facility approved or rejected recently
            var recentCutoffUtc = nowUtc.AddDays(-RecentUpdatesDays);
            var recentUpdates = new List<(DateTime DecisionTime, NotificationItemDto Dto)>();

            if (_currentUser.FacilityType == FacilityType.DistributionCenter)
            {
                var decidedReceipts = await _context.StockReceipts
                    .AsNoTracking()
                    .Include(r => r.Facility)
                    .Include(r => r.Supplier)
                    .Include(r => r.ApprovedBy)
                    .Include(r => r.CreatedBy)
                    .Include(r => r.Items)
                    .Where(r =>
                        r.FacilityId == facilityId &&
                        (r.Status == DocumentStatus.Completed || r.Status == DocumentStatus.Rejected) &&
                        (r.ApprovedAt ?? r.CreatedAt) >= recentCutoffUtc)
                    .OrderByDescending(r => r.ApprovedAt ?? r.CreatedAt)
                    .Take(8)
                    .ToListAsync();

                foreach (var r in decidedReceipts)
                {
                    var isApproved = r.Status == DocumentStatus.Completed;
                    var decidedAt = r.ApprovedAt ?? r.CreatedAt;
                    var totalValue = r.Items.Sum(i => i.Quantity * i.UnitCost);
                    var reviewer = !string.IsNullOrWhiteSpace(r.ApprovedBy?.FullName)
                        ? r.ApprovedBy.FullName
                        : "Facility Manager";
                    var facilityLabel = FormatFacilityLabel(r.Facility);
                    var supplier = string.IsNullOrWhiteSpace(r.Supplier?.Name) ? "Supplier" : r.Supplier.Name;
                    var actionWord = isApproved ? "Approved" : "Rejected";

                    recentUpdates.Add((decidedAt, new NotificationItemDto
                    {
                        Id = isApproved ? $"rcp-approved-{r.Id}" : $"rcp-rejected-{r.Id}",
                        Category = "update",
                        Severity = isApproved ? "success" : "danger",
                        Title = $"Receipt {r.Code} {(isApproved ? "approved" : "rejected")}",
                        Description = $"{actionWord} by {reviewer} at {facilityLabel} • {supplier} • {r.Items.Count} lot(s), {totalValue:N0} VND",
                        Url = $"/Receipts/Details/{r.Id}",
                        Timestamp = FormatVietnamTimestamp(decidedAt)
                    }));
                }
            }

            var decidedIssues = await _context.StockIssues
                .AsNoTracking()
                .Include(i => i.Facility)
                .Include(i => i.ApprovedBy)
                .Include(i => i.CreatedBy)
                .Include(i => i.Items)
                .Where(i =>
                    i.FacilityId == facilityId &&
                    i.IssueType != IssueType.DailySale &&
                    (i.Status == DocumentStatus.Completed || i.Status == DocumentStatus.Rejected) &&
                    (i.ApprovedAt ?? i.CreatedAt) >= recentCutoffUtc)
                .OrderByDescending(i => i.ApprovedAt ?? i.CreatedAt)
                .Take(8)
                .ToListAsync();

            foreach (var i in decidedIssues)
            {
                var isApproved = i.Status == DocumentStatus.Completed;
                var decidedAt = i.ApprovedAt ?? i.CreatedAt;
                var reviewer = !string.IsNullOrWhiteSpace(i.ApprovedBy?.FullName)
                    ? i.ApprovedBy.FullName
                    : "Manager";
                var facilityLabel = FormatFacilityLabel(i.Facility);
                var docLabel = i.IssueType == IssueType.Disposal ? "Disposal" : "Supplier Return";
                var actionWord = isApproved ? "Approved" : "Rejected";
                var reasonPart = string.IsNullOrWhiteSpace(i.Reason) ? string.Empty : $" — {Truncate(i.Reason, 60)}";

                recentUpdates.Add((decidedAt, new NotificationItemDto
                {
                    Id = isApproved ? $"iss-approved-{i.Id}" : $"iss-rejected-{i.Id}",
                    Category = "update",
                    Severity = isApproved ? "success" : "danger",
                    Title = $"{docLabel} {i.Code} {(isApproved ? "approved" : "rejected")}",
                    Description = $"{actionWord} by {reviewer} at {facilityLabel} • {i.Items.Count} lot(s), {i.TotalValue:N0} VND{reasonPart}",
                    Url = $"/Issues/Details/{i.Id}",
                    Timestamp = FormatVietnamTimestamp(decidedAt)
                }));
            }

            results.AddRange(
                recentUpdates
                    .OrderByDescending(u => u.DecisionTime)
                    .Take(10)
                    .Select(u => u.Dto));

            return results.Take(FacilityMaxItems).ToList();
        }

        private async Task<List<NotificationItemDto>> BuildChainWideNotificationsAsync(
            DateOnly today,
            DateTime nowUtc)
        {
            var thresholds = await LoadApprovalThresholdsAsync();
            var facilityManagers = await _userManager.GetUsersInRoleAsync(AppRoles.FacilityManager);
            var facilityManagerIds = facilityManagers.Select(u => u.Id).ToHashSet();

            var exceptionApprovals = new List<(DateTime SortTime, NotificationItemDto Dto)>();
            var standardApprovals = new List<(DateTime SortTime, NotificationItemDto Dto)>();

            // 1. Chain-wide Pending Transfer Orders (Urgent = Exception tier, Normal = Standard tier)
            var pendingTransfers = await _context.TransferOrders
                .AsNoTracking()
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .Include(t => t.CreatedBy)
                .Include(t => t.Items)
                .Where(t => t.Status == TransferOrderStatus.PendingApproval)
                .OrderByDescending(t => t.IsUrgent)
                .ThenByDescending(t => t.CreatedAt)
                .Take(ChainWideMaxItems)
                .ToListAsync();

            foreach (var t in pendingTransfers)
            {
                var totalUnits = t.Items.Sum(i => i.RequestedQuantity);
                var creator = string.IsNullOrWhiteSpace(t.CreatedBy?.FullName) ? "Manager" : t.CreatedBy.FullName;
                var routeLabel = $"{FormatFacilityShort(t.FromFacility)} -> {FormatFacilityShort(t.ToFacility)}";

                var dto = new NotificationItemDto
                {
                    Id = $"trf-pending-{t.Id}",
                    Category = "approval",
                    Severity = t.IsUrgent ? "danger" : "champagne",
                    Title = t.IsUrgent
                        ? $"Urgent Transfer {t.Code} awaiting SCM approval"
                        : $"Transfer {t.Code} awaiting approval",
                    Description = $"Submitted by {creator} • {routeLabel} • {t.Items.Count} line(s), {totalUnits:N0} unit(s)",
                    Url = $"/Transfers/Details/{t.Id}",
                    Timestamp = FormatVietnamTimestamp(t.CreatedAt)
                };

                if (t.IsUrgent)
                {
                    exceptionApprovals.Add((t.CreatedAt, dto));
                }
                else
                {
                    standardApprovals.Add((t.CreatedAt, dto));
                }
            }

            // 2. Chain-wide Pending Disposals & Supplier Returns (High-value or Maker-Checker = Exception tier)
            var pendingIssues = await _context.StockIssues
                .AsNoTracking()
                .Include(i => i.Facility)
                .Include(i => i.CreatedBy)
                .Include(i => i.Items)
                .Where(i =>
                    i.Status == DocumentStatus.PendingApproval &&
                    i.IssueType != IssueType.DailySale)
                .OrderByDescending(i => i.TotalValue)
                .ThenByDescending(i => i.CreatedAt)
                .Take(ChainWideMaxItems)
                .ToListAsync();

            foreach (var i in pendingIssues)
            {
                var isException = i.IssueType == IssueType.Disposal &&
                    (i.TotalValue > thresholds.DisposalValueThreshold || facilityManagerIds.Contains(i.CreatedById));
                var creator = string.IsNullOrWhiteSpace(i.CreatedBy?.FullName) ? "Staff" : i.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(i.Facility);
                var docLabel = i.IssueType == IssueType.Disposal ? "Disposal" : "Supplier Return";
                var exceptionReason = i.TotalValue > thresholds.DisposalValueThreshold
                    ? $" • Exceeds {thresholds.DisposalValueThreshold:N0} VND threshold"
                    : (isException ? " • Maker-Checker escalation" : string.Empty);

                var dto = new NotificationItemDto
                {
                    Id = $"iss-pending-{i.Id}",
                    Category = "approval",
                    Severity = "champagne",
                    Title = isException
                        ? $"Exception {docLabel} {i.Code} awaiting SCM approval"
                        : $"{docLabel} {i.Code} awaiting approval",
                    Description = $"Submitted by {creator} at {facilityLabel} • {i.Items.Count} lot(s), {i.TotalValue:N0} VND{exceptionReason}",
                    Url = $"/Issues/Details/{i.Id}",
                    Timestamp = FormatVietnamTimestamp(i.CreatedAt)
                };

                if (isException)
                {
                    exceptionApprovals.Add((i.CreatedAt, dto));
                }
                else
                {
                    standardApprovals.Add((i.CreatedAt, dto));
                }
            }

            // 3. Chain-wide Pending Stocktakes (High-variance or Maker-Checker = Exception tier)
            var pendingStocktakes = await _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.CreatedBy)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .Where(s => s.Status == DocumentStatus.PendingApproval)
                .OrderByDescending(s => s.CreatedAt)
                .Take(ChainWideMaxItems)
                .ToListAsync();

            var stocktakeSubmitTimes = await LoadPendingSubmitTimesAsync(
                nameof(Stocktake),
                pendingStocktakes.Select(s => s.Id).ToList());

            foreach (var s in pendingStocktakes)
            {
                var (varVal, _, varPct, nonZeroCount) = ComputeStocktakeVariance(s.Items);
                var isException = varVal > thresholds.StocktakeVarianceValueThreshold ||
                    varPct > thresholds.StocktakeVariancePercentThreshold ||
                    facilityManagerIds.Contains(s.CreatedById);
                var submitTime = stocktakeSubmitTimes.TryGetValue(s.Id, out var loggedAt) ? loggedAt : s.CreatedAt;
                var creator = string.IsNullOrWhiteSpace(s.CreatedBy?.FullName) ? "Staff" : s.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(s.Facility);

                var dto = new NotificationItemDto
                {
                    Id = $"stk-pending-{s.Id}",
                    Category = "approval",
                    Severity = "champagne",
                    Title = isException
                        ? $"Exception Stocktake {s.Code} awaiting SCM approval"
                        : $"Stocktake {s.Code} awaiting review",
                    Description = $"Submitted by {creator} at {facilityLabel} • {s.Items.Count} lot(s), {nonZeroCount} variance(s) ({varVal:N0} VND / {varPct:0.##}%)",
                    Url = $"/Stocktakes/Details/{s.Id}",
                    Timestamp = FormatVietnamTimestamp(submitTime)
                };

                if (isException)
                {
                    exceptionApprovals.Add((submitTime, dto));
                }
                else
                {
                    standardApprovals.Add((submitTime, dto));
                }
            }

            // 4. Chain-wide Pending Goods Receipts (<2/3 Shelf-life exception = Exception tier)
            var pendingReceipts = await _context.StockReceipts
                .AsNoTracking()
                .Include(r => r.Facility)
                .Include(r => r.Supplier)
                .Include(r => r.CreatedBy)
                .Include(r => r.Items)
                .Where(r => r.Status == DocumentStatus.PendingApproval)
                .OrderByDescending(r => r.CreatedAt)
                .Take(ChainWideMaxItems)
                .ToListAsync();

            foreach (var r in pendingReceipts)
            {
                var totalValue = r.Items.Sum(i => i.Quantity * i.UnitCost);
                var hasException = HasShelfLifeException(r.Items, today, thresholds.MinReceiptShelfLifeRatio, thresholds.ExceptionReceiptShelfLifeRatio);
                var creator = string.IsNullOrWhiteSpace(r.CreatedBy?.FullName) ? "Warehouse Staff" : r.CreatedBy.FullName;
                var facilityLabel = FormatFacilityLabel(r.Facility);
                var supplier = string.IsNullOrWhiteSpace(r.Supplier?.Name) ? "Supplier" : r.Supplier.Name;
                var exceptionTag = hasException ? " • <2/3 shelf-life exception" : string.Empty;

                var dto = new NotificationItemDto
                {
                    Id = $"rcp-pending-{r.Id}",
                    Category = "approval",
                    Severity = "champagne",
                    Title = hasException
                        ? $"Shelf-Life Exception Receipt {r.Code} awaiting approval"
                        : $"Receipt {r.Code} awaiting approval",
                    Description = $"Submitted by {creator} at {facilityLabel} • {supplier} • {r.Items.Count} lot(s), {totalValue:N0} VND{exceptionTag}",
                    Url = $"/Receipts/Details/{r.Id}",
                    Timestamp = FormatVietnamTimestamp(r.CreatedAt)
                };

                if (hasException)
                {
                    exceptionApprovals.Add((r.CreatedAt, dto));
                }
                else
                {
                    standardApprovals.Add((r.CreatedAt, dto));
                }
            }

            var results = new List<NotificationItemDto>(ChainWideMaxItems);
            results.AddRange(exceptionApprovals.OrderByDescending(x => x.SortTime).Select(x => x.Dto));
            results.AddRange(standardApprovals.OrderByDescending(x => x.SortTime).Select(x => x.Dto));

            if (results.Count < ChainWideMaxItems)
            {
                var remainingSlots = ChainWideMaxItems - results.Count;
                var chainAnalytics = await _analyticsService.GetFacilityProductAnalyticsAsync();

                var criticalAlerts = chainAnalytics
                    .Where(a =>
                        a.Status == StockHealthStatus.OutOfStock ||
                        a.Status == StockHealthStatus.CriticalLow)
                    .OrderBy(a => a.Status)
                    .ThenBy(a => a.DaysOfSupply ?? 0m)
                    .ThenByDescending(a => a.EffectiveDailyDemand)
                    .ThenBy(a => a.FacilityCode)
                    .ThenBy(a => a.ProductCode)
                    .Take(remainingSlots)
                    .ToList();

                foreach (var alert in criticalAlerts)
                {
                    var isOut = alert.Status == StockHealthStatus.OutOfStock;
                    var dosPart = alert.DaysOfSupply.HasValue ? $", {alert.DaysOfSupply.Value:0.#}d supply" : string.Empty;
                    var alertUrl = _currentUser.IsSupplyChainManager
                        ? $"/Coordination?targetFacilityId={alert.FacilityId}&productId={alert.ProductId}"
                        : $"/StockLots?facilityId={alert.FacilityId}&search={Uri.EscapeDataString(alert.ProductCode)}&includeZeroStock=true";

                    results.Add(new NotificationItemDto
                    {
                        Id = $"alt-stockout-{alert.FacilityId}-{alert.ProductId}",
                        Category = "alert",
                        Severity = "danger",
                        Title = isOut
                            ? $"Stockout at {alert.FacilityCode}: {alert.ProductCode} — {alert.ProductName}"
                            : $"Critical shortage at {alert.FacilityCode}: {alert.ProductCode} — {alert.ProductName}",
                        Description = $"{alert.FacilityName} ({alert.Province}) • Available: {alert.AvailableStock:N0} {alert.Unit} (Min: {alert.MinStock:N0}, Target: {alert.TargetStock:N0}{dosPart})",
                        Url = alertUrl,
                        Timestamp = FormatVietnamTimestamp(nowUtc)
                    });
                }
            }

            return results.Take(ChainWideMaxItems).ToList();
        }

        private async Task<ApprovalThresholds> LoadApprovalThresholdsAsync()
        {
            var keys = new[]
            {
                "DisposalApprovalThreshold",
                "StocktakeVarianceValueThreshold",
                "StocktakeVariancePercentThreshold",
                "MinReceiptShelfLifeRatio",
                "ExceptionReceiptShelfLifeRatio"
            };

            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => keys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            decimal ParseDecimal(string key, decimal fallback) =>
                settings.TryGetValue(key, out var raw) &&
                decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var val) &&
                val > 0m
                    ? val
                    : fallback;

            double ParseRatio(string key, double fallback) =>
                settings.TryGetValue(key, out var raw) &&
                double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) &&
                val > 0d && val <= 1d
                    ? val
                    : fallback;

            return new ApprovalThresholds(
                DisposalValueThreshold: ParseDecimal("DisposalApprovalThreshold", 5000000m),
                StocktakeVarianceValueThreshold: ParseDecimal("StocktakeVarianceValueThreshold", 2000000m),
                StocktakeVariancePercentThreshold: ParseDecimal("StocktakeVariancePercentThreshold", 5m),
                MinReceiptShelfLifeRatio: ParseRatio("MinReceiptShelfLifeRatio", 0.6667d),
                ExceptionReceiptShelfLifeRatio: ParseRatio("ExceptionReceiptShelfLifeRatio", 0.3333d));
        }

        private async Task<Dictionary<int, DateTime>> LoadPendingSubmitTimesAsync(
            string documentType,
            List<int> documentIds)
        {
            if (documentIds.Count == 0)
            {
                return new Dictionary<int, DateTime>();
            }

            var logs = await _context.DocumentStatusLogs
                .AsNoTracking()
                .Where(l =>
                    l.DocumentType == documentType &&
                    documentIds.Contains(l.DocumentId) &&
                    l.ToStatus == nameof(DocumentStatus.PendingApproval))
                .Select(l => new { l.DocumentId, l.ChangedAt })
                .ToListAsync();

            return logs
                .GroupBy(l => l.DocumentId)
                .ToDictionary(g => g.Key, g => g.Max(x => x.ChangedAt));
        }

        private static (decimal VarianceValue, int BookQty, decimal VariancePercent, int NonZeroCount) ComputeStocktakeVariance(
            IEnumerable<StocktakeItem> items)
        {
            var list = items.ToList();
            var varianceValue = list.Sum(i => Math.Abs(i.Variance) * (i.Batch?.UnitCost ?? 0m));
            var bookQty = list.Sum(i => i.BookQuantity);
            var absVarianceQty = list.Sum(i => Math.Abs(i.Variance));
            var nonZeroCount = list.Count(i => i.Variance != 0);

            var variancePercent = bookQty > 0
                ? Math.Round(absVarianceQty * 100.0m / bookQty, 2)
                : (varianceValue > 0m ? 100m : 0m);

            return (varianceValue, bookQty, variancePercent, nonZeroCount);
        }

        private static bool HasShelfLifeException(
            IEnumerable<StockReceiptItem> items,
            DateOnly referenceDate,
            double minNormalRatio,
            double exceptionRatio)
        {
            foreach (var item in items)
            {
                var totalDays = item.ExpiryDate.DayNumber - item.ManufactureDate.DayNumber;
                var remainingDays = item.ExpiryDate.DayNumber - referenceDate.DayNumber;
                if (totalDays <= 0 || remainingDays <= 0)
                {
                    continue;
                }

                var ratio = (double)remainingDays / totalDays;
                if (ratio >= exceptionRatio && ratio < minNormalRatio)
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatFacilityLabel(Facility? facility)
        {
            if (facility == null)
            {
                return "Facility";
            }

            return string.IsNullOrWhiteSpace(facility.Name)
                ? facility.Code
                : $"{facility.Code} ({facility.Name})";
        }

        private static string FormatFacilityShort(Facility? facility)
        {
            if (facility == null)
            {
                return "?";
            }

            return !string.IsNullOrWhiteSpace(facility.Code) ? facility.Code : facility.Name;
        }

        private static string Truncate(string value, int maxLength)
        {
            var trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : $"{trimmed[..(maxLength - 1)]}…";
        }

        private static string FormatVietnamTimestamp(DateTime utcDateTime)
        {
            var specifiedUtc = utcDateTime.Kind == DateTimeKind.Utc
                ? utcDateTime
                : DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);

            return new DateTimeOffset(specifiedUtc)
                .ToOffset(TimeSpan.FromHours(7))
                .ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        private sealed record ApprovalThresholds(
            decimal DisposalValueThreshold,
            decimal StocktakeVarianceValueThreshold,
            decimal StocktakeVariancePercentThreshold,
            double MinReceiptShelfLifeRatio,
            double ExceptionReceiptShelfLifeRatio);
    }

    public class NotificationsResponseDto
    {
        [JsonPropertyName("items")]
        public List<NotificationItemDto> Items { get; set; } = new();

        [JsonPropertyName("generatedAt")]
        public string GeneratedAt { get; set; } = string.Empty;
    }

    public class NotificationItemDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;

        [JsonPropertyName("severity")]
        public string Severity { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = string.Empty;
    }
}
