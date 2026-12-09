using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Policy = "ChainWideApprove")]
    public class CoordinationController : Controller
    {
        private const string DocType = nameof(TransferOrder);

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IInventoryAnalyticsService _analyticsService;

        public CoordinationController(
            AppDbContext context,
            ICurrentUserService currentUser,
            IInventoryAnalyticsService analyticsService)
        {
            _context = context;
            _currentUser = currentUser;
            _analyticsService = analyticsService;
        }

        private static bool IsShortage(StockHealthStatus s) =>
            s == StockHealthStatus.OutOfStock ||
            s == StockHealthStatus.CriticalLow ||
            s == StockHealthStatus.LowStock;

        [HttpGet]
        public async Task<IActionResult> Index(int? targetFacilityId, int? productId)
        {
            var all = await _analyticsService.GetFacilityProductAnalyticsAsync();

            var shortages = all
                .Where(a => IsShortage(a.Status))
                .OrderBy(a => (int)a.Status)
                .ThenBy(a => a.DaysOfSupply ?? 0m)
                .ThenBy(a => a.FacilityCode)
                .ToList();

            var vm = new CoordinationViewModel { Shortages = shortages };

            FacilityProductAnalyticsDto? selected = null;
            if (targetFacilityId.HasValue && productId.HasValue)
            {
                selected = all.FirstOrDefault(a =>
                    a.FacilityId == targetFacilityId.Value && a.ProductId == productId.Value);
            }
            selected ??= shortages.FirstOrDefault();

            if (selected == null)
            {
                return View(vm);
            }

            vm.Selected = selected;
            var targetId = selected.FacilityId;
            var prodId = selected.ProductId;

            vm.InTransitOrApprovedQty = await _context.TransferOrderItems
                .AsNoTracking()
                .Where(i => i.ProductId == prodId &&
                            i.TransferOrder!.ToFacilityId == targetId &&
                            (i.TransferOrder.Status == TransferOrderStatus.Approved ||
                             i.TransferOrder.Status == TransferOrderStatus.InTransit))
                .SumAsync(i => (int?)i.RequestedQuantity) ?? 0;

            vm.NetShortageToTarget = Math.Max(0, selected.TargetStock - selected.AvailableStock - vm.InTransitOrApprovedQty);
            vm.MinimumSafetyGap = Math.Max(0, selected.MinStock - selected.AvailableStock - vm.InTransitOrApprovedQty);
            vm.IsUrgent = selected.Status == StockHealthStatus.OutOfStock || selected.Status == StockHealthStatus.CriticalLow;

            var targetFacility = await _context.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == targetId);
            if (targetFacility == null)
            {
                return View(vm);
            }

            vm.Donors = await BuildDonorsAsync(targetFacility, selected.StorageType, prodId, all, vm.NetShortageToTarget);
            foreach (var d in vm.Donors)
            {
                d.TransferQuantity = d.SuggestedQty;
            }

            return View(vm);
        }

        private async Task<List<CoordinationDonorRowViewModel>> BuildDonorsAsync(
            Facility target,
            StorageType storageType,
            int productId,
            List<FacilityProductAnalyticsDto> all,
            int netShortage)
        {
            var settingKeys = new[] { "SameProvinceTransitDays", "SameRegionTransitDays", "CrossRegionTransitDays" };
            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => settingKeys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            decimal Parse(string key, decimal fallback) =>
                settings.TryGetValue(key, out var raw) &&
                decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
                    ? v : fallback;

            var sameProvince = Parse("SameProvinceTransitDays", 0.5m);
            var sameRegion = Parse("SameRegionTransitDays", 1.0m);
            var crossRegion = Parse("CrossRegionTransitDays", 2.0m);

            var transitMap = await _context.TransitTimes
                .AsNoTracking()
                .Where(t => t.ToFacilityId == target.Id)
                .ToDictionaryAsync(t => t.FromFacilityId, t => t.TransitDays);

            var candidates = await _context.Facilities
                .AsNoTracking()
                .Where(f => f.IsActive && f.Id != target.Id &&
                    (storageType == StorageType.Ambient ||
                     (storageType == StorageType.Chilled && f.HasChilledStorage) ||
                     (storageType == StorageType.Frozen && f.HasFrozenStorage)))
                .ToListAsync();

            var analyticsByFacility = all
                .Where(a => a.ProductId == productId)
                .GroupBy(a => a.FacilityId)
                .ToDictionary(g => g.Key, g => g.First());

            var rows = new List<CoordinationDonorRowViewModel>();
            foreach (var donor in candidates)
            {
                if (!analyticsByFacility.TryGetValue(donor.Id, out var da))
                {
                    continue;
                }

                int protectedMin;
                int surplus;
                if (donor.Type == FacilityType.DistributionCenter)
                {
                    protectedMin = 0;
                    surplus = da.AvailableStock;
                }
                else
                {
                    protectedMin = da.MinStock;
                    surplus = Math.Max(0, da.AvailableStock - da.MinStock);
                }

                if (surplus <= 0)
                {
                    continue;
                }

                decimal transit;
                if (transitMap.TryGetValue(donor.Id, out var configured))
                {
                    transit = configured;
                }
                else if (donor.Province == target.Province)
                {
                    transit = sameProvince;
                }
                else if (donor.Region == target.Region)
                {
                    transit = sameRegion;
                }
                else
                {
                    transit = crossRegion;
                }

                rows.Add(new CoordinationDonorRowViewModel
                {
                    FromFacilityId = donor.Id,
                    FacilityCode = donor.Code,
                    FacilityName = donor.Name,
                    FacilityType = donor.Type,
                    Province = donor.Province,
                    TransitDays = transit,
                    AvailableStock = da.AvailableStock,
                    ProtectedMinStock = protectedMin,
                    TransferableSurplus = surplus
                });
            }

            var sorted = rows
                .OrderBy(r => r.TransitDays)
                .ThenBy(r => r.FacilityType)
                .ThenByDescending(r => r.TransferableSurplus)
                .ToList();

            var remaining = netShortage;
            foreach (var r in sorted)
            {
                r.SuggestedQty = Math.Min(r.TransferableSurplus, Math.Max(0, remaining));
                remaining -= r.SuggestedQty;
            }

            return sorted;
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> DispatchTransfers(CoordinationDispatchInput model)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

            IActionResult Back(string error)
            {
                TempData["Error"] = error;
                return RedirectToAction(nameof(Index), new { targetFacilityId = model.TargetFacilityId, productId = model.ProductId });
            }

            var selectedDonors = (model.Donors ?? new())
                .Where(d => d.TransferQuantity > 0)
                .GroupBy(d => d.FromFacilityId)
                .Select(g => new CoordinationDonorInput { FromFacilityId = g.Key, TransferQuantity = g.Sum(x => x.TransferQuantity) })
                .ToList();

            var target = await _context.Facilities.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == model.TargetFacilityId && f.IsActive);
            if (target == null)
            {
                return Back("Target facility is invalid or inactive.");
            }

            var product = await _context.Products.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == model.ProductId && p.IsActive);
            if (product == null)
            {
                return Back("Product is invalid or inactive.");
            }

            if ((product.StorageType == StorageType.Chilled && !target.HasChilledStorage) ||
                (product.StorageType == StorageType.Frozen && !target.HasFrozenStorage))
            {
                return Back($"Target '{target.Code}' does not support {product.StorageType} storage required by {product.Code}.");
            }

            if (selectedDonors.Count == 0)
            {
                return Back("Please enter a transfer quantity greater than 0 for at least one donor facility.");
            }

            if (selectedDonors.Any(d => d.FromFacilityId == target.Id))
            {
                return Back("A donor facility cannot be the same as the target facility.");
            }

            var donorFacilities = await _context.Facilities.AsNoTracking()
                .Where(f => f.IsActive && selectedDonors.Select(d => d.FromFacilityId).Contains(f.Id))
                .ToDictionaryAsync(f => f.Id);

            var reason = string.IsNullOrWhiteSpace(model.Reason) ? null : model.Reason.Trim();
            if (reason != null && reason.Length > 500)
            {
                reason = reason[..500];
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var now = DateTime.UtcNow;
                var prefix = $"TRF-{today:yyyyMMdd}-";
                var latestCode = await _context.TransferOrders
                    .AsNoTracking()
                    .Where(t => t.Code.StartsWith(prefix))
                    .OrderByDescending(t => t.Code)
                    .Select(t => t.Code)
                    .FirstOrDefaultAsync();

                var seq = 1;
                if (!string.IsNullOrEmpty(latestCode) &&
                    int.TryParse(latestCode.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    seq = parsed + 1;
                }

                var created = new List<TransferOrder>();
                var totalUnits = 0;

                foreach (var donor in selectedDonors)
                {
                    if (!donorFacilities.TryGetValue(donor.FromFacilityId, out var fromFacility))
                    {
                        await tx.RollbackAsync();
                        return Back($"Donor facility #{donor.FromFacilityId} is invalid or inactive.");
                    }

                    var lots = await _context.StockLots
                        .Include(sl => sl.Batch)
                        .Where(sl => sl.FacilityId == donor.FromFacilityId &&
                                     sl.Batch != null &&
                                     sl.Batch.ProductId == product.Id &&
                                     sl.Batch.ExpiryDate >= today &&
                                     (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                        .OrderBy(sl => sl.Batch!.ExpiryDate)
                        .ThenBy(sl => sl.Batch!.Id)
                        .ToListAsync();

                    var available = lots.Sum(sl => sl.QuantityAvailable);
                    if (available < donor.TransferQuantity)
                    {
                        await tx.RollbackAsync();
                        return Back($"Donor '{fromFacility.Code} — {fromFacility.Name}' has only {available:N0} non-expired available {product.Unit}(s) of {product.Code}, but {donor.TransferQuantity:N0} were requested. No transfer orders were created.");
                    }

                    var order = new TransferOrder
                    {
                        Code = $"{prefix}{seq++:D4}",
                        FromFacilityId = fromFacility.Id,
                        ToFacilityId = target.Id,
                        IsUrgent = model.IsUrgent,
                        Reason = reason,
                        Status = TransferOrderStatus.Approved,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now,
                        ApprovedById = _currentUser.UserId,
                        ApprovedAt = now
                    };

                    var remaining = donor.TransferQuantity;
                    foreach (var lot in lots)
                    {
                        if (remaining <= 0) break;
                        var alloc = Math.Min(remaining, lot.QuantityAvailable);
                        if (alloc <= 0) continue;

                        lot.QuantityReserved += alloc;
                        remaining -= alloc;
                        order.Items.Add(new TransferOrderItem
                        {
                            ProductId = product.Id,
                            BatchId = lot.BatchId,
                            RequestedQuantity = alloc
                        });
                    }

                    _context.TransferOrders.Add(order);
                    created.Add(order);
                    totalUnits += donor.TransferQuantity;
                }

                // First save to obtain order IDs for logs.
                await _context.SaveChangesAsync();

                foreach (var order in created)
                {
                    var qty = order.Items.Sum(i => i.RequestedQuantity);

                    _context.DocumentStatusLogs.Add(new DocumentStatusLog
                    {
                        DocumentType = DocType,
                        DocumentId = order.Id,
                        FromStatus = TransferOrderStatus.Draft.ToString(),
                        ToStatus = TransferOrderStatus.Approved.ToString(),
                        ChangedById = _currentUser.UserId!,
                        ChangedAt = now,
                        Note = "Created and approved via Supply Chain Coordination (FEFO reserved)."
                    });

                    _context.AuditLogs.Add(new AuditLog
                    {
                        UserId = _currentUser.UserId,
                        Action = "CoordinateTransfer",
                        EntityName = nameof(TransferOrder),
                        EntityId = order.Id.ToString(),
                        Details = $"Coordination created and approved {order.Code}: {qty:N0} x {product.Code} to {target.Code} (Urgent={order.IsUrgent}).",
                        CreatedAt = now
                    });
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Created and approved {created.Count} {(model.IsUrgent ? "urgent " : "")}transfer order(s) ({string.Join(", ", created.Select(c => c.Code))}) dispatching {totalUnits:N0} {product.Unit}(s) of {product.Code} to {target.Code}.";
                return RedirectToAction("Index", "Transfers");
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                return Back("Concurrency conflict while reserving stock lots. Another user changed the stock; please review and retry.");
            }
        }
    }
}
