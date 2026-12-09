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
    public class IssuesController : Controller
    {
        private const string DocType = nameof(StockIssue);

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly UserManager<ApplicationUser> _userManager;

        public IssuesController(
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

        private async Task<decimal> LoadDisposalThresholdAsync()
        {
            var raw = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => s.Key == "DisposalApprovalThreshold")
                .Select(s => s.Value)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(raw) &&
                decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
                parsed > 0m)
            {
                return parsed;
            }

            return 5000000m;
        }

        private async Task<HashSet<string>> GetFacilityManagerUserIdsAsync()
        {
            var managers = await _userManager.GetUsersInRoleAsync(AppRoles.FacilityManager);
            return managers.Select(u => u.Id).ToHashSet();
        }

        private async Task<string> GenerateIssueCodeAsync(DateOnly today)
        {
            var prefix = $"ISS-{today:yyyyMMdd}-";
            var latestCode = await _context.StockIssues
                .AsNoTracking()
                .Where(i => i.Code.StartsWith(prefix))
                .OrderByDescending(i => i.Code)
                .Select(i => i.Code)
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

        private static (int RemainingDays, LotExpiryStatus Status) ClassifyExpiry(
            DateOnly today,
            DateOnly expiryDate,
            int warningDays)
        {
            var remaining = expiryDate.DayNumber - today.DayNumber;
            if (today > expiryDate)
            {
                return (remaining, LotExpiryStatus.Expired);
            }

            if (remaining <= warningDays)
            {
                return (remaining, LotExpiryStatus.NearExpiry);
            }

            return (remaining, LotExpiryStatus.Valid);
        }

        private async Task<List<SaleProductOptionViewModel>> LoadSaleProductOptionsAsync(int facilityId, DateOnly today)
        {
            var validLots = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl =>
                    sl.FacilityId == facilityId &&
                    sl.Batch != null &&
                    sl.Batch.ExpiryDate >= today &&
                    (sl.QuantityOnHand - sl.QuantityReserved) > 0 &&
                    sl.Batch.Product != null &&
                    sl.Batch.Product.IsActive)
                .OrderBy(sl => sl.Batch!.ExpiryDate)
                .ThenBy(sl => sl.Batch!.Id)
                .ToListAsync();

            return validLots
                .GroupBy(sl => sl.Batch!.Product!)
                .OrderBy(g => g.Key.Code)
                .Select(g => new SaleProductOptionViewModel
                {
                    ProductId = g.Key.Id,
                    Code = g.Key.Code,
                    Name = g.Key.Name,
                    Unit = g.Key.Unit,
                    StorageType = g.Key.StorageType,
                    AvailableQuantity = g.Sum(x => x.QuantityOnHand - x.QuantityReserved),
                    EstimatedUnitCost = g.First().Batch!.UnitCost
                })
                .ToList();
        }

        private async Task<List<IssueLotOptionViewModel>> LoadIssueLotOptionsAsync(
            int facilityId,
            IssueType issueType,
            DateOnly today)
        {
            var query = _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl =>
                    sl.FacilityId == facilityId &&
                    sl.Batch != null &&
                    sl.Batch.Product != null &&
                    (sl.QuantityOnHand - sl.QuantityReserved) > 0);

            if (issueType == IssueType.ReturnToSupplier)
            {
                query = query.Where(sl => sl.Batch!.ExpiryDate >= today);
            }

            var lots = await query
                .OrderBy(sl => sl.Batch!.ExpiryDate)
                .ThenBy(sl => sl.Batch!.Product!.Code)
                .ToListAsync();

            var result = new List<IssueLotOptionViewModel>(lots.Count);
            foreach (var sl in lots)
            {
                var batch = sl.Batch!;
                var product = batch.Product!;
                var (remDays, expStatus) = ClassifyExpiry(today, batch.ExpiryDate, product.ExpiryWarningDays);

                result.Add(new IssueLotOptionViewModel
                {
                    StockLotId = sl.Id,
                    BatchId = sl.BatchId,
                    ProductId = product.Id,
                    ProductCode = product.Code,
                    ProductName = product.Name,
                    Unit = product.Unit,
                    StorageType = product.StorageType,
                    BatchNumber = batch.BatchNumber,
                    ExpiryDate = batch.ExpiryDate,
                    RemainingDays = remDays,
                    ExpiryStatus = expStatus,
                    AvailableQuantity = sl.QuantityOnHand - sl.QuantityReserved,
                    UnitCost = batch.UnitCost
                });
            }

            return result;
        }

        public async Task<IActionResult> Index(
            int? facilityId,
            IssueType? issueType,
            DocumentStatus? status,
            string? search)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var threshold = await LoadDisposalThresholdAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();

            var query = _context.StockIssues
                .AsNoTracking()
                .Include(i => i.Facility)
                .Include(i => i.CreatedBy)
                .Include(i => i.Items)
                .AsQueryable();

            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
                query = query.Where(i => i.FacilityId == effectiveFacilityId.Value);
            }
            else
            {
                effectiveFacilityId = facilityId;
                if (effectiveFacilityId.HasValue)
                {
                    query = query.Where(i => i.FacilityId == effectiveFacilityId.Value);
                }
            }

            if (issueType.HasValue)
            {
                query = query.Where(i => i.IssueType == issueType.Value);
            }

            if (status.HasValue)
            {
                query = query.Where(i => i.Status == status.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(i => i.Code.Contains(term));
            }

            var issues = await query
                .OrderByDescending(i => i.CreatedAt)
                .ThenByDescending(i => i.Id)
                .Take(200)
                .ToListAsync();

            var rows = issues.Select(i => new IssueRowViewModel
            {
                Id = i.Id,
                Code = i.Code,
                FacilityCode = i.Facility?.Code ?? string.Empty,
                FacilityName = i.Facility?.Name ?? string.Empty,
                IssueType = i.IssueType,
                Status = i.Status,
                ItemCount = i.Items.Count,
                TotalValue = i.TotalValue,
                RequiresSupplyChainApproval = i.IssueType == IssueType.Disposal &&
                    (i.TotalValue > threshold || facilityManagerIds.Contains(i.CreatedById)),
                CreatedByName = i.CreatedBy?.FullName ?? string.Empty,
                CreatedAt = i.CreatedAt
            }).ToList();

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

            var isFacilityStaffOrMgr = (_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager) &&
                _currentUser.FacilityId.HasValue;

            var vm = new IssuesIndexViewModel
            {
                CanRecordDailySale = isFacilityStaffOrMgr && _currentUser.FacilityType == FacilityType.Supermarket,
                CanCreateDisposal = isFacilityStaffOrMgr,
                CanCreateReturnToSupplier = _currentUser.IsWarehouseStaff &&
                    _currentUser.FacilityType == FacilityType.DistributionCenter &&
                    _currentUser.FacilityId.HasValue,
                DisposalApprovalThreshold = threshold,
                SelectedFacilityId = effectiveFacilityId,
                SelectedIssueType = issueType,
                SelectedStatus = status,
                Search = search,
                Issues = rows
            };

            return View(vm);
        }

        public async Task<IActionResult> Details(int id)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var issue = await _context.StockIssues
                .AsNoTracking()
                .Include(i => i.Facility)
                .Include(i => i.CreatedBy)
                .Include(i => i.ApprovedBy)
                .Include(i => i.Items)
                    .ThenInclude(item => item.Product)
                .Include(i => i.Items)
                    .ThenInclude(item => item.Batch)
                .FirstOrDefaultAsync(i => i.Id == id);

            if (issue == null)
            {
                return NotFound();
            }

            if (!_currentUser.IsChainWideRole && issue.FacilityId != _currentUser.FacilityId)
            {
                return Forbid();
            }

            var threshold = await LoadDisposalThresholdAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
            var creatorIsFacilityMgr = facilityManagerIds.Contains(issue.CreatedById);

            var requiresScm = issue.IssueType == IssueType.Disposal &&
                (issue.TotalValue > threshold || creatorIsFacilityMgr);

            string routingDesc;
            if (issue.IssueType == IssueType.DailySale)
            {
                routingDesc = "Auto-completed on submission via FEFO lot allocation (no approval required).";
            }
            else if (issue.IssueType == IssueType.ReturnToSupplier)
            {
                routingDesc = "Requires Distribution Center Facility Manager approval (Maker-Checker).";
            }
            else if (issue.TotalValue > threshold)
            {
                routingDesc = $"Requires Supply Chain Manager Approval (> {threshold:N0} VND).";
            }
            else if (creatorIsFacilityMgr)
            {
                routingDesc = "Requires Supply Chain Manager Approval (Created by Facility Manager — Maker-Checker).";
            }
            else
            {
                routingDesc = $"Facility Manager Approval (<= {threshold:N0} VND threshold).";
            }

            var isEligibleRoleAndScope = requiresScm
                ? _currentUser.IsSupplyChainManager
                : (_currentUser.IsFacilityManager && _currentUser.FacilityId == issue.FacilityId);

            var statusLogs = await _context.DocumentStatusLogs
                .AsNoTracking()
                .Include(l => l.ChangedBy)
                .Where(l => l.DocumentType == DocType && l.DocumentId == issue.Id)
                .OrderByDescending(l => l.ChangedAt)
                .ThenByDescending(l => l.Id)
                .ToListAsync();

            var vm = new IssueDetailsViewModel
            {
                Issue = issue,
                Today = GetVietnamToday(),
                DisposalApprovalThreshold = threshold,
                CreatorIsFacilityManager = creatorIsFacilityMgr,
                RequiresSupplyChainManagerApproval = requiresScm,
                ApprovalRoutingDescription = routingDesc,
                CanSubmit = issue.Status == DocumentStatus.Draft &&
                    issue.CreatedById == _currentUser.UserId &&
                    issue.FacilityId == _currentUser.FacilityId,
                CanApproveOrReject = issue.Status == DocumentStatus.PendingApproval &&
                    issue.IssueType != IssueType.DailySale &&
                    isEligibleRoleAndScope &&
                    issue.CreatedById != _currentUser.UserId,
                IsSameUserMakerCheckerBlocked = issue.Status == DocumentStatus.PendingApproval &&
                    issue.IssueType != IssueType.DailySale &&
                    isEligibleRoleAndScope &&
                    issue.CreatedById == _currentUser.UserId,
                StatusLogs = statusLogs
            };

            return View(vm);
        }

        // ----- A. End-of-Day Daily Sale Recording (Supermarket only, Auto-FEFO) -----
        [HttpGet]
        public async Task<IActionResult> RecordSale()
        {
            if (_currentUser.IsSystemAdmin ||
                !(_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager) ||
                _currentUser.FacilityType != FacilityType.Supermarket ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var today = GetVietnamToday();
            ViewData["Today"] = today.ToString("yyyy-MM-dd");
            ViewData["Products"] = await LoadSaleProductOptionsAsync(_currentUser.FacilityId.Value, today);

            var vm = new RecordSaleViewModel
            {
                Reason = $"End-of-day POS sales ({today:yyyy-MM-dd})",
                Items = new List<SaleLineInputViewModel>
                {
                    new SaleLineInputViewModel { Quantity = 1 }
                }
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> RecordSale(RecordSaleViewModel model)
        {
            if (_currentUser.IsSystemAdmin ||
                !(_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager) ||
                _currentUser.FacilityType != FacilityType.Supermarket ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var facilityId = _currentUser.FacilityId.Value;
            var today = GetVietnamToday();
            ViewData["Today"] = today.ToString("yyyy-MM-dd");

            model.Items = (model.Items ?? new List<SaleLineInputViewModel>())
                .Where(i => i.ProductId > 0 || i.Quantity > 0)
                .ToList();

            if (model.Items.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "Please add at least one product line.");
            }

            var seenProducts = new HashSet<int>();
            for (var idx = 0; idx < model.Items.Count; idx++)
            {
                var line = model.Items[idx];
                if (line.ProductId <= 0)
                {
                    ModelState.AddModelError(string.Empty, $"Line {idx + 1}: Please select a product.");
                    continue;
                }

                if (!seenProducts.Add(line.ProductId))
                {
                    ModelState.AddModelError(string.Empty, $"Line {idx + 1}: Duplicate product selected. Please combine quantities on a single row.");
                }

                if (line.Quantity <= 0)
                {
                    ModelState.AddModelError(string.Empty, $"Line {idx + 1}: Sold quantity must be greater than 0.");
                }
            }

            if (!ModelState.IsValid)
            {
                if (model.Items.Count == 0)
                {
                    model.Items.Add(new SaleLineInputViewModel { Quantity = 1 });
                }

                ViewData["Products"] = await LoadSaleProductOptionsAsync(facilityId, today);
                return View(model);
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var now = DateTime.UtcNow;
                var code = await GenerateIssueCodeAsync(today);
                var cleanReason = string.IsNullOrWhiteSpace(model.Reason)
                    ? $"End-of-day POS sales ({today:yyyy-MM-dd})"
                    : model.Reason.Trim();

                var issue = new StockIssue
                {
                    Code = code,
                    FacilityId = facilityId,
                    IssueType = IssueType.DailySale,
                    Status = DocumentStatus.Completed,
                    Reason = cleanReason,
                    CreatedById = _currentUser.UserId!,
                    CreatedAt = now,
                    ApprovedById = _currentUser.UserId,
                    ApprovedAt = now
                };

                var pendingMovements = new List<(int ProductId, int BatchId, int DeductedQty, int QtyBefore, int QtyAfter)>();

                foreach (var line in model.Items)
                {
                    var product = await _context.Products
                        .AsNoTracking()
                        .FirstOrDefaultAsync(p => p.Id == line.ProductId && p.IsActive);

                    if (product == null)
                    {
                        await tx.RollbackAsync();
                        ModelState.AddModelError(string.Empty, "One of the selected products is invalid or inactive.");
                        ViewData["Products"] = await LoadSaleProductOptionsAsync(facilityId, today);
                        return View(model);
                    }

                    // Query non-expired available StockLots at this Supermarket in strict FEFO order
                    var fefoLots = await _context.StockLots
                        .Include(sl => sl.Batch)
                        .Where(sl =>
                            sl.FacilityId == facilityId &&
                            sl.Batch != null &&
                            sl.Batch.ProductId == line.ProductId &&
                            sl.Batch.ExpiryDate >= today &&
                            (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                        .OrderBy(sl => sl.Batch!.ExpiryDate)
                        .ThenBy(sl => sl.Batch!.Id)
                        .ToListAsync();

                    var totalAvailable = fefoLots.Sum(sl => sl.QuantityOnHand - sl.QuantityReserved);
                    if (totalAvailable < line.Quantity)
                    {
                        await tx.RollbackAsync();
                        ModelState.AddModelError(
                            string.Empty,
                            $"Insufficient non-expired stock for '{product.Code} — {product.Name}'. Requested: {line.Quantity:N0}, Available: {totalAvailable:N0}.");
                        ViewData["Products"] = await LoadSaleProductOptionsAsync(facilityId, today);
                        return View(model);
                    }

                    var remaining = line.Quantity;
                    foreach (var lot in fefoLots)
                    {
                        if (remaining <= 0)
                        {
                            break;
                        }

                        var availInLot = lot.QuantityOnHand - lot.QuantityReserved;
                        var deduct = Math.Min(remaining, availInLot);
                        if (deduct <= 0)
                        {
                            continue;
                        }

                        var qtyBefore = lot.QuantityOnHand;
                        lot.QuantityOnHand -= deduct;
                        var qtyAfter = lot.QuantityOnHand;
                        remaining -= deduct;

                        issue.Items.Add(new StockIssueItem
                        {
                            ProductId = line.ProductId,
                            BatchId = lot.BatchId,
                            Quantity = deduct,
                            UnitCost = lot.Batch!.UnitCost,
                            Note = $"Auto-FEFO ({lot.Batch.BatchNumber}, Exp {lot.Batch.ExpiryDate:yyyy-MM-dd})"
                        });

                        pendingMovements.Add((line.ProductId, lot.BatchId, deduct, qtyBefore, qtyAfter));
                    }
                }

                issue.TotalValue = issue.Items.Sum(i => i.Quantity * i.UnitCost);
                _context.StockIssues.Add(issue);
                await _context.SaveChangesAsync();

                foreach (var pm in pendingMovements)
                {
                    _context.StockMovements.Add(new StockMovement
                    {
                        FacilityId = facilityId,
                        ProductId = pm.ProductId,
                        BatchId = pm.BatchId,
                        MovementType = MovementType.Sale,
                        QuantityChange = -pm.DeductedQty,
                        QuantityBefore = pm.QtyBefore,
                        QuantityAfter = pm.QtyAfter,
                        DocumentType = DocType,
                        DocumentId = issue.Id,
                        DocumentCode = issue.Code,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now,
                        Note = cleanReason
                    });
                }

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = issue.Id,
                    FromStatus = "New",
                    ToStatus = DocumentStatus.Completed.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = "Recorded end-of-day sales with automatic FEFO deduction."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "RecordSale",
                    EntityName = nameof(StockIssue),
                    EntityId = issue.Id.ToString(),
                    Details = $"Recorded DailySale {issue.Code} ({issue.Items.Count} FEFO lot deduction(s), Total={issue.TotalValue:N0} VND).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Daily sale '{issue.Code}' recorded and deducted via FEFO ({issue.Items.Count} lot allocation(s)).";
                return RedirectToAction(nameof(Details), new { id = issue.Id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                ModelState.AddModelError(string.Empty, "Concurrency conflict: Stock lot quantities changed while recording sales. Please submit again.");
                ViewData["Products"] = await LoadSaleProductOptionsAsync(facilityId, today);
                return View(model);
            }
        }

        // ----- B & C. Create Disposal or Return to Supplier -----
        [HttpGet]
        public async Task<IActionResult> Create(IssueType issueType = IssueType.Disposal)
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            if (issueType == IssueType.DailySale)
            {
                return RedirectToAction(nameof(RecordSale));
            }

            if (issueType == IssueType.ReturnToSupplier)
            {
                if (!_currentUser.IsWarehouseStaff || _currentUser.FacilityType != FacilityType.DistributionCenter)
                {
                    return Forbid();
                }
            }
            else if (!(_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager))
            {
                return Forbid();
            }

            var today = GetVietnamToday();
            ViewData["Today"] = today.ToString("yyyy-MM-dd");
            ViewData["DisposalThreshold"] = await LoadDisposalThresholdAsync();
            ViewData["CanReturnToSupplier"] = _currentUser.IsWarehouseStaff &&
                _currentUser.FacilityType == FacilityType.DistributionCenter;
            ViewData["LotOptions"] = await LoadIssueLotOptionsAsync(_currentUser.FacilityId.Value, issueType, today);

            var vm = new IssueCreateViewModel
            {
                IssueType = issueType,
                Items = new List<IssueLotLineInputViewModel>
                {
                    new IssueLotLineInputViewModel { Quantity = 1 }
                }
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(IssueCreateViewModel model, string submitAction = "Submit")
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            if (model.IssueType == IssueType.DailySale)
            {
                return BadRequest("Use RecordSale for daily sales.");
            }

            if (model.IssueType == IssueType.ReturnToSupplier)
            {
                if (!_currentUser.IsWarehouseStaff || _currentUser.FacilityType != FacilityType.DistributionCenter)
                {
                    return Forbid();
                }
            }
            else if (!(_currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager))
            {
                return Forbid();
            }

            var facilityId = _currentUser.FacilityId.Value;
            var today = GetVietnamToday();
            var threshold = await LoadDisposalThresholdAsync();

            ViewData["Today"] = today.ToString("yyyy-MM-dd");
            ViewData["DisposalThreshold"] = threshold;
            ViewData["CanReturnToSupplier"] = _currentUser.IsWarehouseStaff &&
                _currentUser.FacilityType == FacilityType.DistributionCenter;

            model.Reason = (model.Reason ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(model.Reason))
            {
                ModelState.AddModelError(nameof(model.Reason), "Reason is required.");
            }

            model.Items = (model.Items ?? new List<IssueLotLineInputViewModel>())
                .Where(i => i.StockLotId > 0 || i.Quantity > 0)
                .ToList();

            if (model.Items.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "Please select at least one stock lot.");
            }

            var lotIds = model.Items.Select(i => i.StockLotId).Distinct().ToList();
            var lotsById = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                .Where(sl => sl.FacilityId == facilityId && lotIds.Contains(sl.Id))
                .ToDictionaryAsync(sl => sl.Id);

            var seenLots = new HashSet<int>();
            for (var idx = 0; idx < model.Items.Count; idx++)
            {
                var line = model.Items[idx];
                var lineNum = idx + 1;

                if (!lotsById.TryGetValue(line.StockLotId, out var lot))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum}: Please select a valid stock lot at your facility.");
                    continue;
                }

                if (!seenLots.Add(line.StockLotId))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum}: Batch '{lot.Batch!.BatchNumber}' is selected more than once.");
                }

                var avail = lot.QuantityOnHand - lot.QuantityReserved;
                if (line.Quantity <= 0 || line.Quantity > avail)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({lot.Batch!.Product!.Code} / {lot.Batch.BatchNumber}): Quantity must be between 1 and {avail:N0}.");
                }

                if (model.IssueType == IssueType.ReturnToSupplier && lot.Batch!.ExpiryDate < today)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({lot.Batch.Product!.Code} / {lot.Batch.BatchNumber}): Expired lots cannot be returned to supplier; use Goods Disposal instead.");
                }
            }

            if (!ModelState.IsValid)
            {
                if (model.Items.Count == 0)
                {
                    model.Items.Add(new IssueLotLineInputViewModel { Quantity = 1 });
                }

                ViewData["LotOptions"] = await LoadIssueLotOptionsAsync(facilityId, model.IssueType, today);
                return View(model);
            }

            var targetStatus = string.Equals(submitAction, "Draft", StringComparison.OrdinalIgnoreCase)
                ? DocumentStatus.Draft
                : DocumentStatus.PendingApproval;

            var now = DateTime.UtcNow;
            var code = await GenerateIssueCodeAsync(today);

            var issue = new StockIssue
            {
                Code = code,
                FacilityId = facilityId,
                IssueType = model.IssueType,
                Status = targetStatus,
                Reason = model.Reason,
                CreatedById = _currentUser.UserId!,
                CreatedAt = now
            };

            foreach (var line in model.Items)
            {
                var lot = lotsById[line.StockLotId];
                issue.Items.Add(new StockIssueItem
                {
                    ProductId = lot.Batch!.ProductId,
                    BatchId = lot.BatchId,
                    Quantity = line.Quantity,
                    UnitCost = lot.Batch.UnitCost,
                    Note = string.IsNullOrWhiteSpace(line.Note) ? null : line.Note.Trim()
                });
            }

            issue.TotalValue = issue.Items.Sum(i => i.Quantity * i.UnitCost);

            _context.StockIssues.Add(issue);
            await _context.SaveChangesAsync();

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = issue.Id,
                FromStatus = "New",
                ToStatus = targetStatus.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = targetStatus == DocumentStatus.PendingApproval
                    ? $"Created {issue.IssueType} and submitted for approval."
                    : $"Saved {issue.IssueType} as draft."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(StockIssue),
                EntityId = issue.Id.ToString(),
                Details = $"Created {issue.IssueType} {issue.Code} (Total={issue.TotalValue:N0} VND, Status={targetStatus}).",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = targetStatus == DocumentStatus.PendingApproval
                ? $"Stock issue '{issue.Code}' created and submitted for approval."
                : $"Stock issue '{issue.Code}' saved as draft.";

            return RedirectToAction(nameof(Details), new { id = issue.Id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int id)
        {
            if (_currentUser.IsSystemAdmin || !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var issue = await _context.StockIssues
                .Include(i => i.Items)
                    .ThenInclude(item => item.Batch)
                .FirstOrDefaultAsync(i => i.Id == id);

            if (issue == null)
            {
                return NotFound();
            }

            if (issue.FacilityId != _currentUser.FacilityId.Value || issue.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (issue.Status != DocumentStatus.Draft)
            {
                TempData["Error"] = "Only draft stock issues can be submitted for approval.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var today = GetVietnamToday();
            foreach (var item in issue.Items)
            {
                var lot = await _context.StockLots
                    .AsNoTracking()
                    .FirstOrDefaultAsync(sl => sl.FacilityId == issue.FacilityId && sl.BatchId == item.BatchId);

                var avail = lot != null ? (lot.QuantityOnHand - lot.QuantityReserved) : 0;
                if (avail < item.Quantity)
                {
                    TempData["Error"] = $"Cannot submit: Batch '{item.Batch?.BatchNumber}' only has {avail:N0} available unit(s), required {item.Quantity:N0}.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (issue.IssueType == IssueType.ReturnToSupplier && item.Batch != null && item.Batch.ExpiryDate < today)
                {
                    TempData["Error"] = $"Cannot submit Return to Supplier: Batch '{item.Batch.BatchNumber}' is expired.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }

            var now = DateTime.UtcNow;
            issue.Status = DocumentStatus.PendingApproval;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = issue.Id,
                FromStatus = DocumentStatus.Draft.ToString(),
                ToStatus = DocumentStatus.PendingApproval.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = "Submitted for approval."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Submit",
                EntityName = nameof(StockIssue),
                EntityId = issue.Id.ToString(),
                Details = $"Submitted {issue.IssueType} {issue.Code} for approval.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Stock issue '{issue.Code}' submitted for approval.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // ----- D. Transactional Approval & Rejection -----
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
                var issue = await _context.StockIssues
                    .Include(i => i.Facility)
                    .Include(i => i.Items)
                        .ThenInclude(item => item.Product)
                    .Include(i => i.Items)
                        .ThenInclude(item => item.Batch)
                    .FirstOrDefaultAsync(i => i.Id == id);

                if (issue == null)
                {
                    return NotFound();
                }

                if (issue.Status != DocumentStatus.PendingApproval || issue.IssueType == IssueType.DailySale)
                {
                    TempData["Error"] = "Only stock issues pending approval can be approved.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (issue.CreatedById == _currentUser.UserId)
                {
                    TempData["Error"] = "Maker-Checker violation: You cannot approve a stock issue created by yourself.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var threshold = await LoadDisposalThresholdAsync();
                var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
                var creatorIsFacilityMgr = facilityManagerIds.Contains(issue.CreatedById);

                var requiresScm = issue.IssueType == IssueType.Disposal &&
                    (issue.TotalValue > threshold || creatorIsFacilityMgr);

                if (requiresScm)
                {
                    if (!_currentUser.IsSupplyChainManager)
                    {
                        return Forbid();
                    }
                }
                else
                {
                    if (!_currentUser.IsFacilityManager || _currentUser.FacilityId != issue.FacilityId)
                    {
                        return Forbid();
                    }
                }

                var today = GetVietnamToday();
                var now = DateTime.UtcNow;
                var cleanNote = string.IsNullOrWhiteSpace(approvalNote) ? null : approvalNote.Trim();
                var movementType = issue.IssueType == IssueType.Disposal
                    ? MovementType.Disposal
                    : MovementType.ReturnToSupplier;

                foreach (var item in issue.Items)
                {
                    if (issue.IssueType == IssueType.ReturnToSupplier && item.Batch != null && item.Batch.ExpiryDate < today)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Cannot approve Return to Supplier: Batch '{item.Batch.BatchNumber}' is expired.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    var lot = await _context.StockLots
                        .FirstOrDefaultAsync(sl => sl.FacilityId == issue.FacilityId && sl.BatchId == item.BatchId);

                    var available = lot != null ? (lot.QuantityOnHand - lot.QuantityReserved) : 0;
                    if (lot == null || available < item.Quantity)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Insufficient available stock for '{item.Product?.Code}' batch '{item.Batch?.BatchNumber}'. Available: {available:N0}, Required: {item.Quantity:N0}.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    var qtyBefore = lot.QuantityOnHand;
                    lot.QuantityOnHand -= item.Quantity;
                    var qtyAfter = lot.QuantityOnHand;

                    _context.StockMovements.Add(new StockMovement
                    {
                        FacilityId = issue.FacilityId,
                        ProductId = item.ProductId,
                        BatchId = item.BatchId,
                        MovementType = movementType,
                        QuantityChange = -item.Quantity,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = qtyAfter,
                        DocumentType = DocType,
                        DocumentId = issue.Id,
                        DocumentCode = issue.Code,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now,
                        Note = cleanNote ?? issue.Reason
                    });
                }

                issue.Status = DocumentStatus.Completed;
                issue.ApprovedById = _currentUser.UserId;
                issue.ApprovedAt = now;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = issue.Id,
                    FromStatus = DocumentStatus.PendingApproval.ToString(),
                    ToStatus = DocumentStatus.Completed.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = cleanNote ?? $"Approved by {_currentUser.Role}."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Approve",
                    EntityName = nameof(StockIssue),
                    EntityId = issue.Id.ToString(),
                    Details = $"Approved {issue.IssueType} {issue.Code} (Total={issue.TotalValue:N0} VND).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Stock issue '{issue.Code}' approved and stock deducted.";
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

            var issue = await _context.StockIssues.FirstOrDefaultAsync(i => i.Id == id);
            if (issue == null)
            {
                return NotFound();
            }

            if (issue.Status != DocumentStatus.PendingApproval || issue.IssueType == IssueType.DailySale)
            {
                TempData["Error"] = "Only stock issues pending approval can be rejected.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (issue.CreatedById == _currentUser.UserId)
            {
                TempData["Error"] = "Maker-Checker violation: You cannot reject a stock issue created by yourself.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var threshold = await LoadDisposalThresholdAsync();
            var facilityManagerIds = await GetFacilityManagerUserIdsAsync();
            var creatorIsFacilityMgr = facilityManagerIds.Contains(issue.CreatedById);
            var requiresScm = issue.IssueType == IssueType.Disposal &&
                (issue.TotalValue > threshold || creatorIsFacilityMgr);

            if (requiresScm)
            {
                if (!_currentUser.IsSupplyChainManager)
                {
                    return Forbid();
                }
            }
            else
            {
                if (!_currentUser.IsFacilityManager || _currentUser.FacilityId != issue.FacilityId)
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

            issue.Status = DocumentStatus.Rejected;
            issue.ApprovedById = _currentUser.UserId;
            issue.ApprovedAt = now;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = issue.Id,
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
                EntityName = nameof(StockIssue),
                EntityId = issue.Id.ToString(),
                Details = $"Rejected {issue.IssueType} {issue.Code}: {cleanReason}",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Stock issue '{issue.Code}' has been rejected.";
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
