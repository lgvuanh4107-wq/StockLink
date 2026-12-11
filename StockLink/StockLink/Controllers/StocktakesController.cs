using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class StocktakesController : Controller
    {
        private const string DocType = nameof(Stocktake);

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly UserManager<ApplicationUser> _userManager;

        public StocktakesController(
            AppDbContext context,
            ICurrentUserService currentUser,
            UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _currentUser = currentUser;
            _userManager = userManager;
        }

        private static DateOnly GetVietnamToday() =>
            DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        private async Task<(decimal ValueThreshold, decimal PercentThreshold)> LoadVarianceThresholdsAsync()
        {
            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => s.Key == "StocktakeVarianceValueThreshold" || s.Key == "StocktakeVariancePercentThreshold")
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            var valThreshold = 2000000m;
            if (settings.TryGetValue("StocktakeVarianceValueThreshold", out var rawVal) &&
                decimal.TryParse(rawVal, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedVal) &&
                parsedVal > 0m)
            {
                valThreshold = parsedVal;
            }

            var pctThreshold = 5m;
            if (settings.TryGetValue("StocktakeVariancePercentThreshold", out var rawPct) &&
                decimal.TryParse(rawPct, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedPct) &&
                parsedPct > 0m)
            {
                pctThreshold = parsedPct;
            }

            return (valThreshold, pctThreshold);
        }

        private async Task<HashSet<string>> GetFacilityManagerUserIdsAsync()
        {
            var managers = await _userManager.GetUsersInRoleAsync(AppRoles.FacilityManager);
            return managers.Select(u => u.Id).ToHashSet();
        }

        private async Task<string> GenerateStocktakeCodeAsync(DateOnly today)
        {
            var prefix = $"STK-{today:yyyyMMdd}-";
            var latestCode = await _context.Stocktakes
                .AsNoTracking()
                .Where(s => s.Code.StartsWith(prefix))
                .OrderByDescending(s => s.Code)
                .Select(s => s.Code)
                .FirstOrDefaultAsync();

            var nextSeq = 1;
            if (!string.IsNullOrEmpty(latestCode) && latestCode.Length > prefix.Length)
            {
                var suffix = latestCode.Substring(prefix.Length);
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    nextSeq = parsed + 1;
                }
            }

            return $"{prefix}{nextSeq:D4}";
        }

        private static (decimal TotalVarianceValue, int TotalBookQty, decimal VariancePercent) ComputeVarianceMetrics(
            IEnumerable<StocktakeItem> items)
        {
            var itemList = items.ToList();
            var totalVarianceValue = itemList.Sum(i => Math.Abs(i.Variance) * (i.Batch?.UnitCost ?? 0m));
            var totalBookQty = itemList.Sum(i => i.BookQuantity);
            var totalAbsVarianceQty = itemList.Sum(i => Math.Abs(i.Variance));

            var variancePercent = totalBookQty > 0
                ? Math.Round(totalAbsVarianceQty * 100.0m / totalBookQty, 2)
                : (totalVarianceValue > 0m ? 100m : 0m);

            return (totalVarianceValue, totalBookQty, variancePercent);
        }

        public async Task<IActionResult> Index(
            int? facilityId,
            DocumentStatus? status,
            string? search)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();

            var query = _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.CreatedBy)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .AsQueryable();

            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
                query = query.Where(s => s.FacilityId == effectiveFacilityId.Value);
            }
            else
            {
                effectiveFacilityId = facilityId;
                if (effectiveFacilityId.HasValue)
                {
                    query = query.Where(s => s.FacilityId == effectiveFacilityId.Value);
                }
            }

            if (status.HasValue)
            {
                query = query.Where(s => s.Status == status.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(s => s.Code.Contains(term));
            }

            var stocktakes = await query
                .OrderByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

            if (_currentUser.IsChainWideRole)
            {
                var facilities = await _context.Facilities
                    .AsNoTracking()
                    .Where(f => f.IsActive)
                    .OrderBy(f => f.Type)
                    .ThenBy(f => f.Code)
                    .Select(f => new { f.Id, Label = $"{f.Code} — {f.Name}" })
                    .ToListAsync();
                ViewBag.Facilities = new SelectList(facilities, "Id", "Label", effectiveFacilityId);
            }

            var rows = new List<StocktakeRowViewModel>(stocktakes.Count);
            foreach (var s in stocktakes)
            {
                var (varVal, _, varPct) = ComputeVarianceMetrics(s.Items);
                var reqScm = varVal > valThreshold || varPct > pctThreshold || facilityManagerIds.Contains(s.CreatedById);

                rows.Add(new StocktakeRowViewModel
                {
                    Id = s.Id,
                    Code = s.Code,
                    FacilityCode = s.Facility?.Code ?? string.Empty,
                    FacilityName = s.Facility?.Name ?? string.Empty,
                    CategoryScope = s.Category?.Name ?? "All Categories",
                    ItemCount = s.Items.Count,
                    TotalVarianceValue = varVal,
                    VariancePercent = varPct,
                    RequiresSupplyChainApproval = reqScm,
                    Status = s.Status,
                    CreatedByName = s.CreatedBy?.FullName ?? string.Empty,
                    CreatedAt = s.CreatedAt
                });
            }

            var vm = new StocktakesIndexViewModel
            {
                CanCreate = (_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager) && _currentUser.FacilityId.HasValue,
                ValueThreshold = valThreshold,
                PercentThreshold = pctThreshold,
                SelectedFacilityId = effectiveFacilityId,
                SelectedStatus = status,
                Search = search,
                Stocktakes = rows
            };

            return View(vm);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsWarehouseStaff && !_currentUser.IsFacilityManager) ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            ViewBag.Categories = new SelectList(
                await _context.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
                "Id",
                "Name");

            return View(new StocktakeCreateViewModel());
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(StocktakeCreateViewModel model)
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsWarehouseStaff && !_currentUser.IsFacilityManager) ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var facilityId = _currentUser.FacilityId.Value;

            var lotsQuery = _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl =>
                    sl.FacilityId == facilityId &&
                    (sl.QuantityOnHand > 0 || sl.QuantityReserved > 0) &&
                    sl.Batch != null &&
                    sl.Batch.Product != null);

            if (model.CategoryId.HasValue)
            {
                lotsQuery = lotsQuery.Where(sl => sl.Batch!.Product!.CategoryId == model.CategoryId.Value);
            }

            var lots = await lotsQuery
                .OrderBy(sl => sl.Batch!.Product!.Code)
                .ThenBy(sl => sl.Batch!.ExpiryDate)
                .ToListAsync();

            if (lots.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "No active stock lots were found at your facility for the selected category scope.");
                ViewBag.Categories = new SelectList(
                    await _context.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
                    "Id",
                    "Name",
                    model.CategoryId);
                return View(model);
            }

            var today = GetVietnamToday();
            var now = DateTime.UtcNow;
            var code = await GenerateStocktakeCodeAsync(today);

            var stocktake = new Stocktake
            {
                Code = code,
                FacilityId = facilityId,
                CategoryId = model.CategoryId,
                Status = DocumentStatus.Draft,
                Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim(),
                CreatedById = _currentUser.UserId!,
                CreatedAt = now
            };

            foreach (var lot in lots)
            {
                stocktake.Items.Add(new StocktakeItem
                {
                    ProductId = lot.Batch!.ProductId,
                    BatchId = lot.BatchId,
                    BookQuantity = lot.QuantityOnHand,
                    CountedQuantity = lot.QuantityOnHand,
                    Variance = 0
                });
            }

            _context.Stocktakes.Add(stocktake);
            await _context.SaveChangesAsync();

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = stocktake.Id,
                FromStatus = "New",
                ToStatus = DocumentStatus.Draft.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = $"Created physical stocktake snapshot ({stocktake.Items.Count} stock lot(s))."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(Stocktake),
                EntityId = stocktake.Id.ToString(),
                Details = $"Created stocktake {stocktake.Code} ({stocktake.Items.Count} lot(s)) at {_currentUser.FacilityName}.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Stocktake '{stocktake.Code}' snapshot created with {stocktake.Items.Count} lot(s). Enter counted quantities below.";
            return RedirectToAction(nameof(EditCount), new { id = stocktake.Id });
        }

        [HttpGet]
        public async Task<IActionResult> EditCount(int id)
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var stocktake = await _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Product)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (stocktake == null)
            {
                return NotFound();
            }

            if (stocktake.FacilityId != _currentUser.FacilityId.Value || stocktake.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (stocktake.Status != DocumentStatus.Draft)
            {
                TempData["Error"] = "Only Draft stocktakes can be edited.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();

            var vm = new StocktakeEditCountViewModel
            {
                StocktakeId = stocktake.Id,
                FacilityId = stocktake.FacilityId,
                Code = stocktake.Code,
                FacilityName = stocktake.Facility?.Name ?? string.Empty,
                CategoryScope = stocktake.Category?.Name ?? "All Categories",
                Note = stocktake.Note,
                ValueThreshold = valThreshold,
                PercentThreshold = pctThreshold,
                CreatorIsFacilityManager = _currentUser.IsFacilityManager,
                Items = stocktake.Items
                    .OrderBy(i => i.Product!.Code)
                    .ThenBy(i => i.Batch!.ExpiryDate)
                    .Select(i => new StocktakeCountLineInputViewModel
                    {
                        ItemId = i.Id,
                        ProductCode = i.Product?.Code ?? string.Empty,
                        ProductName = i.Product?.Name ?? string.Empty,
                        Unit = i.Product?.Unit ?? string.Empty,
                        BatchNumber = i.Batch?.BatchNumber ?? string.Empty,
                        Barcode = i.Product?.Barcode,
                        ExpiryDate = i.Batch?.ExpiryDate ?? DateOnly.MinValue,
                        UnitCost = i.Batch?.UnitCost ?? 0m,
                        BookQuantity = i.BookQuantity,
                        CountedQuantity = i.CountedQuantity,
                        Reason = i.Reason
                    })
                    .ToList()
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> EditCount(StocktakeEditCountViewModel model, string submitAction = "Draft")
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var stocktake = await _context.Stocktakes
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Product)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(s => s.Id == model.StocktakeId);

            if (stocktake == null)
            {
                return NotFound();
            }

            if (stocktake.FacilityId != _currentUser.FacilityId.Value || stocktake.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (stocktake.Status != DocumentStatus.Draft)
            {
                TempData["Error"] = "Only Draft stocktakes can be edited.";
                return RedirectToAction(nameof(Details), new { id = stocktake.Id });
            }

            var inputByItemId = (model.Items ?? new List<StocktakeCountLineInputViewModel>())
                .ToDictionary(x => x.ItemId, x => x);

            foreach (var item in stocktake.Items)
            {
                if (!inputByItemId.TryGetValue(item.Id, out var line))
                {
                    continue;
                }

                if (line.CountedQuantity < 0)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"{item.Product?.Code} / {item.Batch?.BatchNumber}: Counted quantity cannot be negative.");
                }

                if (line.CountedQuantity != item.BookQuantity && string.IsNullOrWhiteSpace(line.Reason))
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"{item.Product?.Code} / {item.Batch?.BatchNumber}: Reason is required when Counted ({line.CountedQuantity}) differs from Book ({item.BookQuantity}).");
                }
            }

            if (!ModelState.IsValid)
            {
                var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();
                model.FacilityId = stocktake.FacilityId;
                model.Code = stocktake.Code;
                model.FacilityName = stocktake.Facility?.Name ?? string.Empty;
                model.CategoryScope = stocktake.Category?.Name ?? "All Categories";
                model.ValueThreshold = valThreshold;
                model.PercentThreshold = pctThreshold;
                model.CreatorIsFacilityManager = _currentUser.IsFacilityManager;

                model.Items = stocktake.Items
                    .OrderBy(i => i.Product!.Code)
                    .ThenBy(i => i.Batch!.ExpiryDate)
                    .Select(i =>
                    {
                        inputByItemId.TryGetValue(i.Id, out var posted);
                        return new StocktakeCountLineInputViewModel
                        {
                            ItemId = i.Id,
                            ProductCode = i.Product?.Code ?? string.Empty,
                            ProductName = i.Product?.Name ?? string.Empty,
                            Unit = i.Product?.Unit ?? string.Empty,
                            BatchNumber = i.Batch?.BatchNumber ?? string.Empty,
                            Barcode = i.Product?.Barcode,
                            ExpiryDate = i.Batch?.ExpiryDate ?? DateOnly.MinValue,
                            UnitCost = i.Batch?.UnitCost ?? 0m,
                            BookQuantity = i.BookQuantity,
                            CountedQuantity = posted?.CountedQuantity ?? i.CountedQuantity,
                            Reason = posted?.Reason ?? i.Reason
                        };
                    })
                    .ToList();

                return View(model);
            }

            foreach (var item in stocktake.Items)
            {
                if (!inputByItemId.TryGetValue(item.Id, out var line))
                {
                    continue;
                }

                item.CountedQuantity = line.CountedQuantity;
                item.Variance = line.CountedQuantity - item.BookQuantity;
                item.Reason = item.Variance != 0 ? line.Reason?.Trim() : null;
            }

            stocktake.Note = string.IsNullOrWhiteSpace(model.Note) ? stocktake.Note : model.Note.Trim();
            var now = DateTime.UtcNow;
            var isSubmit = string.Equals(submitAction, "Submit", StringComparison.OrdinalIgnoreCase);

            if (isSubmit)
            {
                stocktake.Status = DocumentStatus.PendingApproval;

                var (varVal, _, varPct) = ComputeVarianceMetrics(stocktake.Items);
                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = stocktake.Id,
                    FromStatus = DocumentStatus.Draft.ToString(),
                    ToStatus = DocumentStatus.PendingApproval.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = $"Submitted count sheet for approval (Variance: {varVal:N0} VND / {varPct:0.##}%)."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Submit",
                    EntityName = nameof(Stocktake),
                    EntityId = stocktake.Id.ToString(),
                    Details = $"Submitted stocktake {stocktake.Code} for approval (Variance={varVal:N0} VND, {varPct:0.##}%).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                TempData["Success"] = $"Stocktake '{stocktake.Code}' submitted for approval.";
                return RedirectToAction(nameof(Details), new { id = stocktake.Id });
            }

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(Stocktake),
                EntityId = stocktake.Id.ToString(),
                Details = $"Saved draft count quantities for stocktake {stocktake.Code}.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Draft count quantities saved for '{stocktake.Code}'.";
            return RedirectToAction(nameof(EditCount), new { id = stocktake.Id });
        }

        public async Task<IActionResult> Details(int id)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var stocktake = await _context.Stocktakes
                .AsNoTracking()
                .Include(s => s.Facility)
                .Include(s => s.Category)
                .Include(s => s.CreatedBy)
                .Include(s => s.ApprovedBy)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Product)
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (stocktake == null)
            {
                return NotFound();
            }

            if (!_currentUser.IsChainWideRole && stocktake.FacilityId != _currentUser.FacilityId)
            {
                return Forbid();
            }

            var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
            var (totalVarVal, totalBookQty, varPct) = ComputeVarianceMetrics(stocktake.Items);
            var creatorIsFacilityMgr = facilityManagerIds.Contains(stocktake.CreatedById);

            var requiresScm = totalVarVal > valThreshold || varPct > pctThreshold || creatorIsFacilityMgr;

            string routingDesc;
            if (totalVarVal > valThreshold || varPct > pctThreshold)
            {
                routingDesc = $"Requires Supply Chain Manager Approval (exceeds {valThreshold:N0} VND or {pctThreshold:0.##}% variance threshold).";
            }
            else if (creatorIsFacilityMgr)
            {
                routingDesc = "Requires Supply Chain Manager Approval (Created by Facility Manager — Maker-Checker).";
            }
            else
            {
                routingDesc = $"Facility Manager Approval (within {valThreshold:N0} VND and {pctThreshold:0.##}% thresholds).";
            }

            var isEligibleRoleAndScope = requiresScm
                ? _currentUser.IsSupplyChainManager
                : (_currentUser.IsFacilityManager && _currentUser.FacilityId == stocktake.FacilityId);

            var statusLogs = await _context.DocumentStatusLogs
                .AsNoTracking()
                .Include(l => l.ChangedBy)
                .Where(l => l.DocumentType == DocType && l.DocumentId == stocktake.Id)
                .OrderByDescending(l => l.ChangedAt)
                .ThenByDescending(l => l.Id)
                .ToListAsync();

            var isCreatorDraft = stocktake.Status == DocumentStatus.Draft &&
                stocktake.CreatedById == _currentUser.UserId &&
                stocktake.FacilityId == _currentUser.FacilityId;

            var vm = new StocktakeDetailsViewModel
            {
                Stocktake = stocktake,
                ValueThreshold = valThreshold,
                PercentThreshold = pctThreshold,
                TotalVarianceValue = totalVarVal,
                VariancePercent = varPct,
                TotalBookQty = totalBookQty,
                TotalCountedQty = stocktake.Items.Sum(i => i.CountedQuantity),
                NonZeroVarianceCount = stocktake.Items.Count(i => i.Variance != 0),
                RequiresSupplyChainApproval = requiresScm,
                ApprovalRoutingDescription = routingDesc,
                CanEditCount = isCreatorDraft,
                CanSubmit = isCreatorDraft,
                CanApproveOrReject = stocktake.Status == DocumentStatus.PendingApproval &&
                    isEligibleRoleAndScope &&
                    stocktake.CreatedById != _currentUser.UserId,
                IsSameUserMakerCheckerBlocked = stocktake.Status == DocumentStatus.PendingApproval &&
                    isEligibleRoleAndScope &&
                    stocktake.CreatedById == _currentUser.UserId,
                StatusLogs = statusLogs
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int id)
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var stocktake = await _context.Stocktakes
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (stocktake == null)
            {
                return NotFound();
            }

            if (stocktake.FacilityId != _currentUser.FacilityId.Value || stocktake.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (stocktake.Status != DocumentStatus.Draft)
            {
                TempData["Error"] = "Only draft stocktakes can be submitted.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (stocktake.Items.Any(i => i.Variance != 0 && string.IsNullOrWhiteSpace(i.Reason)))
            {
                TempData["Error"] = "Please enter a variance reason for every lot where Counted Quantity differs from Book Quantity before submitting.";
                return RedirectToAction(nameof(EditCount), new { id });
            }

            var now = DateTime.UtcNow;
            var (varVal, _, varPct) = ComputeVarianceMetrics(stocktake.Items);
            stocktake.Status = DocumentStatus.PendingApproval;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = stocktake.Id,
                FromStatus = DocumentStatus.Draft.ToString(),
                ToStatus = DocumentStatus.PendingApproval.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = $"Submitted for approval (Variance: {varVal:N0} VND / {varPct:0.##}%)."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Submit",
                EntityName = nameof(Stocktake),
                EntityId = stocktake.Id.ToString(),
                Details = $"Submitted stocktake {stocktake.Code} for approval.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Stocktake '{stocktake.Code}' submitted for approval.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(int id, string? approvalNote)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var stocktake = await _context.Stocktakes
                    .Include(s => s.Facility)
                    .Include(s => s.Items)
                        .ThenInclude(i => i.Product)
                    .Include(s => s.Items)
                        .ThenInclude(i => i.Batch)
                    .FirstOrDefaultAsync(s => s.Id == id);

                if (stocktake == null)
                {
                    return NotFound();
                }

                if (stocktake.Status != DocumentStatus.PendingApproval)
                {
                    TempData["Error"] = "Only stocktakes pending approval can be approved.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (stocktake.CreatedById == _currentUser.UserId)
                {
                    TempData["Error"] = "Maker-Checker violation: You cannot approve a stocktake created by yourself.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();
                var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
                var (totalVarVal, _, varPct) = ComputeVarianceMetrics(stocktake.Items);
                var creatorIsFacilityMgr = facilityManagerIds.Contains(stocktake.CreatedById);

                var requiresScm = totalVarVal > valThreshold || varPct > pctThreshold || creatorIsFacilityMgr;
                if (requiresScm)
                {
                    if (!_currentUser.IsSupplyChainManager)
                    {
                        return Forbid();
                    }
                }
                else
                {
                    if (!_currentUser.IsFacilityManager || _currentUser.FacilityId != stocktake.FacilityId)
                    {
                        return Forbid();
                    }
                }

                var now = DateTime.UtcNow;
                var cleanNote = string.IsNullOrWhiteSpace(approvalNote) ? null : approvalNote.Trim();
                var adjustedLots = 0;

                foreach (var item in stocktake.Items.Where(i => i.Variance != 0))
                {
                    var lot = await _context.StockLots
                        .FirstOrDefaultAsync(sl => sl.FacilityId == stocktake.FacilityId && sl.BatchId == item.BatchId);

                    if (lot == null)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Stock lot for batch '{item.Batch?.BatchNumber}' no longer exists at {stocktake.Facility?.Code}.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    if (lot.QuantityOnHand != item.BookQuantity)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Cannot approve: Book stock for '{item.Product?.Code}' batch '{item.Batch?.BatchNumber}' changed from {item.BookQuantity:N0} to {lot.QuantityOnHand:N0} after this stocktake snapshot was created. Please create a new stocktake.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    if (item.CountedQuantity < lot.QuantityReserved)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Cannot adjust '{item.Product?.Code}' batch '{item.Batch?.BatchNumber}' to {item.CountedQuantity:N0} because {lot.QuantityReserved:N0} unit(s) are currently reserved for an active transfer.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    var qtyBefore = lot.QuantityOnHand;
                    lot.QuantityOnHand = item.CountedQuantity;
                    var qtyAfter = lot.QuantityOnHand;
                    var actualChange = qtyAfter - qtyBefore;
                    adjustedLots++;

                    _context.StockMovements.Add(new StockMovement
                    {
                        FacilityId = stocktake.FacilityId,
                        ProductId = item.ProductId,
                        BatchId = item.BatchId,
                        MovementType = MovementType.StocktakeAdjustment,
                        QuantityChange = actualChange,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = qtyAfter,
                        DocumentType = DocType,
                        DocumentId = stocktake.Id,
                        DocumentCode = stocktake.Code,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now,
                        Note = item.Reason ?? stocktake.Note ?? "Stocktake adjustment"
                    });
                }

                stocktake.Status = DocumentStatus.Completed;
                stocktake.ApprovedById = _currentUser.UserId;
                stocktake.ApprovedAt = now;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = stocktake.Id,
                    FromStatus = DocumentStatus.PendingApproval.ToString(),
                    ToStatus = DocumentStatus.Completed.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = cleanNote ?? $"Approved by {_currentUser.Role} ({adjustedLots} lot adjustment(s) posted)."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Approve",
                    EntityName = nameof(Stocktake),
                    EntityId = stocktake.Id.ToString(),
                    Details = $"Approved stocktake {stocktake.Code} ({adjustedLots} lot adjustment(s), Variance={totalVarVal:N0} VND / {varPct:0.##}%).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Stocktake '{stocktake.Code}' approved and {adjustedLots} inventory adjustment(s) applied.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict: One or more stock lots were modified concurrently. Please review and try again.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Reject(int id, string? rejectionReason)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var stocktake = await _context.Stocktakes
                .Include(s => s.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (stocktake == null)
            {
                return NotFound();
            }

            if (stocktake.Status != DocumentStatus.PendingApproval)
            {
                TempData["Error"] = "Only stocktakes pending approval can be rejected.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (stocktake.CreatedById == _currentUser.UserId)
            {
                TempData["Error"] = "Maker-Checker violation: You cannot reject a stocktake created by yourself.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var (valThreshold, pctThreshold) = await LoadVarianceThresholdsAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
            var (totalVarVal, _, varPct) = ComputeVarianceMetrics(stocktake.Items);
            var creatorIsFacilityMgr = facilityManagerIds.Contains(stocktake.CreatedById);
            var requiresScm = totalVarVal > valThreshold || varPct > pctThreshold || creatorIsFacilityMgr;

            if (requiresScm)
            {
                if (!_currentUser.IsSupplyChainManager)
                {
                    return Forbid();
                }
            }
            else
            {
                if (!_currentUser.IsFacilityManager || _currentUser.FacilityId != stocktake.FacilityId)
                {
                    return Forbid();
                }
            }

            if (string.IsNullOrWhiteSpace(rejectionReason))
            {
                TempData["Error"] = "Please provide a rejection reason.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var now = DateTime.UtcNow;
            var cleanReason = rejectionReason.Trim();

            stocktake.Status = DocumentStatus.Rejected;
            stocktake.ApprovedById = _currentUser.UserId;
            stocktake.ApprovedAt = now;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = stocktake.Id,
                FromStatus = DocumentStatus.PendingApproval.ToString(),
                ToStatus = DocumentStatus.Rejected.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = cleanReason
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Reject",
                EntityName = nameof(Stocktake),
                EntityId = stocktake.Id.ToString(),
                Details = $"Rejected stocktake {stocktake.Code}: {cleanReason}",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Stocktake '{stocktake.Code}' rejected.";
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
