using System.Globalization;
using Microsoft.AspNetCore.Authorization;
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
    public class ReceiptsController : Controller
    {
        private const string DocType = nameof(StockReceipt);

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public ReceiptsController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        private static DateOnly GetVietnamToday() =>
            DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        private async Task<(double MinNormalRatio, double ExceptionRatio)> LoadShelfLifeThresholdsAsync()
        {
            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => s.Key == "MinReceiptShelfLifeRatio" || s.Key == "ExceptionReceiptShelfLifeRatio")
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            var minNormal = 0.6667;
            if (settings.TryGetValue("MinReceiptShelfLifeRatio", out var rawMin) &&
                double.TryParse(rawMin, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedMin) &&
                parsedMin > 0 && parsedMin <= 1)
            {
                minNormal = parsedMin;
            }

            var exception = 0.3333;
            if (settings.TryGetValue("ExceptionReceiptShelfLifeRatio", out var rawExc) &&
                double.TryParse(rawExc, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedExc) &&
                parsedExc > 0 && parsedExc <= 1)
            {
                exception = parsedExc;
            }

            return (minNormal, exception);
        }

        private static (int TotalDays, int RemainingDays, double Ratio, ShelfLifeCheckStatus Status) EvaluateShelfLife(
            DateOnly referenceDate,
            DateOnly manufactureDate,
            DateOnly expiryDate,
            double minNormalRatio,
            double exceptionRatio)
        {
            var totalDays = expiryDate.DayNumber - manufactureDate.DayNumber;
            var remainingDays = expiryDate.DayNumber - referenceDate.DayNumber;
            if (totalDays <= 0 || remainingDays <= 0)
            {
                return (Math.Max(0, totalDays), remainingDays, 0d, ShelfLifeCheckStatus.BelowMinimum);
            }

            var ratio = (double)remainingDays / totalDays;
            if (ratio < exceptionRatio)
            {
                return (totalDays, remainingDays, ratio, ShelfLifeCheckStatus.BelowMinimum);
            }

            if (ratio < minNormalRatio)
            {
                return (totalDays, remainingDays, ratio, ShelfLifeCheckStatus.ExceptionRequired);
            }

            return (totalDays, remainingDays, ratio, ShelfLifeCheckStatus.Normal);
        }

        private async Task<string> GenerateReceiptCodeAsync(DateOnly today)
        {
            var prefix = $"RCV-{today:yyyyMMdd}-";
            var latestCode = await _context.StockReceipts
                .AsNoTracking()
                .Where(r => r.Code.StartsWith(prefix))
                .OrderByDescending(r => r.Code)
                .Select(r => r.Code)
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

        private async Task PopulateCreateDropdownsAsync(Facility facility, int? selectedSupplierId = null)
        {
            var suppliers = await _context.Suppliers
                .AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.Code)
                .Select(s => new { s.Id, Label = $"{s.Code} — {s.Name}" })
                .ToListAsync();

            ViewBag.Suppliers = new SelectList(suppliers, "Id", "Label", selectedSupplierId);
            ViewData["Facility"] = facility;

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.IsActive)
                .OrderBy(p => p.Code)
                .Select(p => new ProductLookupOptionViewModel
                {
                    Id = p.Id,
                    Code = p.Code,
                    Name = p.Name,
                    Unit = p.Unit,
                    StorageType = p.StorageType,
                    StandardShelfLifeDays = p.StandardShelfLifeDays,
                    ReferenceCost = p.ReferenceCost
                })
                .ToListAsync();

            ViewData["Products"] = products;
        }

        public async Task<IActionResult> Index(
            int? facilityId,
            int? supplierId,
            DocumentStatus? status,
            string? search)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var (minNormalRatio, exceptionRatio) = await LoadShelfLifeThresholdsAsync();

            // Supermarket facility-scoped users cannot access DC supplier receipts
            if (!_currentUser.IsChainWideRole && _currentUser.FacilityType != FacilityType.DistributionCenter)
            {
                return View(new ReceiptsIndexViewModel
                {
                    IsSupermarketRestriction = true,
                    MinNormalRatio = minNormalRatio,
                    ExceptionRatio = exceptionRatio
                });
            }

            var query = _context.StockReceipts
                .AsNoTracking()
                .Include(r => r.Facility)
                .Include(r => r.Supplier)
                .Include(r => r.CreatedBy)
                .Include(r => r.Items)
                .AsQueryable();

            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
                query = query.Where(r => r.FacilityId == effectiveFacilityId.Value);
            }
            else
            {
                effectiveFacilityId = facilityId;
                if (effectiveFacilityId.HasValue)
                {
                    query = query.Where(r => r.FacilityId == effectiveFacilityId.Value);
                }
            }

            if (supplierId.HasValue)
            {
                query = query.Where(r => r.SupplierId == supplierId.Value);
            }

            if (status.HasValue)
            {
                query = query.Where(r => r.Status == status.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(r => r.Code.Contains(term));
            }

            var receipts = await query
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            var today = GetVietnamToday();
            var rows = new List<ReceiptRowViewModel>(receipts.Count);

            foreach (var r in receipts)
            {
                var refDate = (r.Status == DocumentStatus.Completed || r.Status == DocumentStatus.Rejected)
                    ? DateOnly.FromDateTime((r.ApprovedAt ?? r.CreatedAt).AddHours(7))
                    : today;

                var hasException = false;
                var hasBlocked = false;
                foreach (var item in r.Items)
                {
                    var eval = EvaluateShelfLife(refDate, item.ManufactureDate, item.ExpiryDate, minNormalRatio, exceptionRatio);
                    if (eval.Status == ShelfLifeCheckStatus.ExceptionRequired)
                    {
                        hasException = true;
                    }
                    else if (eval.Status == ShelfLifeCheckStatus.BelowMinimum)
                    {
                        hasBlocked = true;
                    }
                }

                rows.Add(new ReceiptRowViewModel
                {
                    Id = r.Id,
                    Code = r.Code,
                    FacilityCode = r.Facility?.Code ?? string.Empty,
                    FacilityName = r.Facility?.Name ?? string.Empty,
                    SupplierCode = r.Supplier?.Code ?? string.Empty,
                    SupplierName = r.Supplier?.Name ?? string.Empty,
                    ItemCount = r.Items.Count,
                    TotalValue = r.Items.Sum(i => i.Quantity * i.UnitCost),
                    Status = r.Status,
                    HasShelfLifeException = hasException,
                    HasBlockedShelfLife = hasBlocked,
                    CreatedByName = r.CreatedBy?.FullName ?? string.Empty,
                    CreatedAt = r.CreatedAt
                });
            }

            if (_currentUser.IsChainWideRole)
            {
                var dcs = await _context.Facilities
                    .AsNoTracking()
                    .Where(f => f.Type == FacilityType.DistributionCenter && f.IsActive)
                    .OrderBy(f => f.Code)
                    .Select(f => new { f.Id, Label = $"{f.Code} — {f.Name}" })
                    .ToListAsync();
                ViewBag.Facilities = new SelectList(dcs, "Id", "Label", effectiveFacilityId);
            }

            var suppliers = await _context.Suppliers
                .AsNoTracking()
                .OrderBy(s => s.Code)
                .Select(s => new { s.Id, Label = $"{s.Code} — {s.Name}" })
                .ToListAsync();
            ViewBag.Suppliers = new SelectList(suppliers, "Id", "Label", supplierId);

            var vm = new ReceiptsIndexViewModel
            {
                IsSupermarketRestriction = false,
                CanCreate = _currentUser.IsWarehouseStaff && _currentUser.FacilityType == FacilityType.DistributionCenter,
                SelectedFacilityId = effectiveFacilityId,
                SelectedSupplierId = supplierId,
                SelectedStatus = status,
                Search = search,
                MinNormalRatio = minNormalRatio,
                ExceptionRatio = exceptionRatio,
                Receipts = rows
            };

            return View(vm);
        }

        public async Task<IActionResult> Details(int id)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            if (!_currentUser.IsChainWideRole && _currentUser.FacilityType != FacilityType.DistributionCenter)
            {
                return Forbid();
            }

            var receipt = await _context.StockReceipts
                .AsNoTracking()
                .Include(r => r.Facility)
                .Include(r => r.Supplier)
                .Include(r => r.CreatedBy)
                .Include(r => r.ApprovedBy)
                .Include(r => r.Items)
                    .ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (receipt == null)
            {
                return NotFound();
            }

            if (!_currentUser.IsChainWideRole && receipt.FacilityId != _currentUser.FacilityId)
            {
                return Forbid();
            }

            var (minNormalRatio, exceptionRatio) = await LoadShelfLifeThresholdsAsync();
            var today = GetVietnamToday();
            var refDate = (receipt.Status == DocumentStatus.Completed || receipt.Status == DocumentStatus.Rejected)
                ? DateOnly.FromDateTime((receipt.ApprovedAt ?? receipt.CreatedAt).AddHours(7))
                : today;

            var lines = new List<ReceiptLineDetailViewModel>();
            foreach (var item in receipt.Items.OrderBy(i => i.Id))
            {
                var eval = EvaluateShelfLife(refDate, item.ManufactureDate, item.ExpiryDate, minNormalRatio, exceptionRatio);
                lines.Add(new ReceiptLineDetailViewModel
                {
                    Item = item,
                    TotalShelfLifeDays = eval.TotalDays,
                    RemainingDays = eval.RemainingDays,
                    RemainingRatio = eval.Ratio,
                    ShelfLifeStatus = eval.Status
                });
            }

            var statusLogs = await _context.DocumentStatusLogs
                .AsNoTracking()
                .Include(l => l.ChangedBy)
                .Where(l => l.DocumentType == DocType && l.DocumentId == receipt.Id)
                .OrderByDescending(l => l.ChangedAt)
                .ThenByDescending(l => l.Id)
                .ToListAsync();

            var isManagerAtSameDc = _currentUser.IsFacilityManager
                && _currentUser.FacilityType == FacilityType.DistributionCenter
                && _currentUser.FacilityId == receipt.FacilityId;

            var vm = new ReceiptDetailsViewModel
            {
                Receipt = receipt,
                ReferenceDate = refDate,
                MinNormalRatio = minNormalRatio,
                ExceptionRatio = exceptionRatio,
                TotalValue = lines.Sum(l => l.LineTotal),
                HasShelfLifeException = lines.Any(l => l.ShelfLifeStatus == ShelfLifeCheckStatus.ExceptionRequired),
                HasBlockedShelfLife = lines.Any(l => l.ShelfLifeStatus == ShelfLifeCheckStatus.BelowMinimum),
                CanSubmit = receipt.Status == DocumentStatus.Draft
                    && _currentUser.IsWarehouseStaff
                    && _currentUser.FacilityType == FacilityType.DistributionCenter
                    && _currentUser.FacilityId == receipt.FacilityId
                    && receipt.CreatedById == _currentUser.UserId,
                CanApproveOrReject = receipt.Status == DocumentStatus.PendingApproval
                    && isManagerAtSameDc
                    && receipt.CreatedById != _currentUser.UserId,
                IsSameUserMakerCheckerBlocked = receipt.Status == DocumentStatus.PendingApproval
                    && isManagerAtSameDc
                    && receipt.CreatedById == _currentUser.UserId,
                Lines = lines,
                StatusLogs = statusLogs
            };

            return View(vm);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            if (_currentUser.IsSystemAdmin ||
                !_currentUser.IsWarehouseStaff ||
                _currentUser.FacilityType != FacilityType.DistributionCenter ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var facility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == _currentUser.FacilityId.Value && f.IsActive);

            if (facility == null)
            {
                return Forbid();
            }

            var today = GetVietnamToday();
            var (minNormal, exceptionRatio) = await LoadShelfLifeThresholdsAsync();
            ViewData["Today"] = today.ToString("yyyy-MM-dd");
            ViewData["MinNormalRatio"] = minNormal;
            ViewData["ExceptionRatio"] = exceptionRatio;

            await PopulateCreateDropdownsAsync(facility);

            var vm = new ReceiptCreateViewModel
            {
                Items = new List<ReceiptItemInputViewModel>
                {
                    new ReceiptItemInputViewModel
                    {
                        ManufactureDate = today.AddDays(-7),
                        ExpiryDate = today.AddDays(173),
                        Quantity = 50
                    }
                }
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ReceiptCreateViewModel model, string submitAction = "Draft")
        {
            if (_currentUser.IsSystemAdmin ||
                !_currentUser.IsWarehouseStaff ||
                _currentUser.FacilityType != FacilityType.DistributionCenter ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var facility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == _currentUser.FacilityId.Value && f.IsActive);

            if (facility == null)
            {
                return Forbid();
            }

            var today = GetVietnamToday();
            var (minNormalRatio, exceptionRatio) = await LoadShelfLifeThresholdsAsync();
            ViewData["Today"] = today.ToString("yyyy-MM-dd");
            ViewData["MinNormalRatio"] = minNormalRatio;
            ViewData["ExceptionRatio"] = exceptionRatio;

            model.Items = (model.Items ?? new List<ReceiptItemInputViewModel>())
                .Where(i => i.ProductId > 0 || !string.IsNullOrWhiteSpace(i.BatchNumber) || i.Quantity > 0)
                .ToList();

            var supplierExists = await _context.Suppliers
                .AsNoTracking()
                .AnyAsync(s => s.Id == model.SupplierId && s.IsActive);

            if (!supplierExists)
            {
                ModelState.AddModelError(nameof(model.SupplierId), "Please select an active supplier.");
            }

            if (model.Items.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "Please add at least one line item to the receipt.");
            }

            var productIds = model.Items.Select(i => i.ProductId).Distinct().ToList();
            var productsById = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && p.IsActive)
                .ToDictionaryAsync(p => p.Id);

            var existingBatches = await _context.Batches
                .AsNoTracking()
                .Where(b => productIds.Contains(b.ProductId))
                .ToListAsync();
            var existingBatchMap = existingBatches
                .ToDictionary(b => (b.ProductId, b.BatchNumber.ToUpperInvariant()), b => b);

            var seenLineKeys = new HashSet<(int ProductId, string BatchNumber)>();

            for (var idx = 0; idx < model.Items.Count; idx++)
            {
                var line = model.Items[idx];
                var lineNum = idx + 1;
                line.BatchNumber = (line.BatchNumber ?? string.Empty).Trim().ToUpperInvariant();

                if (!productsById.TryGetValue(line.ProductId, out var product))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum}: Please select a valid active product.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line.BatchNumber))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Batch number is required.");
                    continue;
                }

                if (!seenLineKeys.Add((line.ProductId, line.BatchNumber)))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Duplicate batch '{line.BatchNumber}' in the same receipt.");
                }

                if (existingBatchMap.TryGetValue((line.ProductId, line.BatchNumber), out var existingBatch) &&
                    existingBatch.ExpiryDate != line.ExpiryDate)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code}): Batch '{line.BatchNumber}' already exists with expiry date {existingBatch.ExpiryDate:yyyy-MM-dd}.");
                }

                if (line.Quantity <= 0)
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Quantity must be greater than 0.");
                }

                if (line.UnitCost < 0)
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Unit cost cannot be negative.");
                }

                // Storage compatibility check
                if (product.StorageType == StorageType.Chilled && !facility.HasChilledStorage)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code}): Facility '{facility.Code}' does not support Chilled storage.");
                }
                else if (product.StorageType == StorageType.Frozen && !facility.HasFrozenStorage)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code}): Facility '{facility.Code}' does not support Frozen storage.");
                }

                // Date & remaining shelf-life rules
                if (line.ExpiryDate <= line.ManufactureDate)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code} / {line.BatchNumber}): Expiry date must be after manufacture date.");
                    continue;
                }

                if (line.ExpiryDate <= today)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code} / {line.BatchNumber}): Batch is already expired or expires today ({line.ExpiryDate:yyyy-MM-dd}).");
                    continue;
                }

                var eval = EvaluateShelfLife(today, line.ManufactureDate, line.ExpiryDate, minNormalRatio, exceptionRatio);
                if (eval.Status == ShelfLifeCheckStatus.BelowMinimum)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        $"Line {lineNum} ({product.Code} / {line.BatchNumber}): Remaining shelf life is {eval.Ratio * 100:0.#}% ({eval.RemainingDays}/{eval.TotalDays} days), below the 1/3 minimum threshold ({exceptionRatio * 100:0.#}%).");
                }
            }

            if (!ModelState.IsValid)
            {
                if (model.Items.Count == 0)
                {
                    model.Items.Add(new ReceiptItemInputViewModel
                    {
                        ManufactureDate = today.AddDays(-7),
                        ExpiryDate = today.AddDays(173),
                        Quantity = 50
                    });
                }

                await PopulateCreateDropdownsAsync(facility, model.SupplierId);
                return View(model);
            }

            var targetStatus = string.Equals(submitAction, "Submit", StringComparison.OrdinalIgnoreCase)
                ? DocumentStatus.PendingApproval
                : DocumentStatus.Draft;

            var now = DateTime.UtcNow;
            var code = await GenerateReceiptCodeAsync(today);

            var receipt = new StockReceipt
            {
                Code = code,
                FacilityId = facility.Id,
                SupplierId = model.SupplierId,
                Status = targetStatus,
                Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim(),
                CreatedById = _currentUser.UserId!,
                CreatedAt = now
            };

            foreach (var line in model.Items)
            {
                receipt.Items.Add(new StockReceiptItem
                {
                    ProductId = line.ProductId,
                    BatchNumber = line.BatchNumber,
                    ManufactureDate = line.ManufactureDate,
                    ExpiryDate = line.ExpiryDate,
                    Quantity = line.Quantity,
                    UnitCost = Math.Round(line.UnitCost, 2)
                });
            }

            _context.StockReceipts.Add(receipt);
            await _context.SaveChangesAsync();

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = receipt.Id,
                FromStatus = "New",
                ToStatus = targetStatus.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = targetStatus == DocumentStatus.PendingApproval
                    ? "Created and submitted for Facility Manager approval."
                    : "Saved as draft."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(StockReceipt),
                EntityId = receipt.Id.ToString(),
                Details = $"Created receipt {receipt.Code} ({receipt.Items.Count} item(s), Status={targetStatus}) at {facility.Code}.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = targetStatus == DocumentStatus.PendingApproval
                ? $"Receipt '{receipt.Code}' created and submitted for approval."
                : $"Receipt '{receipt.Code}' saved as draft.";

            return RedirectToAction(nameof(Details), new { id = receipt.Id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int id)
        {
            if (_currentUser.IsSystemAdmin ||
                !_currentUser.IsWarehouseStaff ||
                _currentUser.FacilityType != FacilityType.DistributionCenter ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var receipt = await _context.StockReceipts
                .Include(r => r.Facility)
                .Include(r => r.Items)
                    .ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (receipt == null)
            {
                return NotFound();
            }

            if (receipt.FacilityId != _currentUser.FacilityId.Value || receipt.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (receipt.Status != DocumentStatus.Draft)
            {
                TempData["Error"] = "Only draft receipts can be submitted for approval.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var today = GetVietnamToday();
            var (minNormalRatio, exceptionRatio) = await LoadShelfLifeThresholdsAsync();

            foreach (var item in receipt.Items)
            {
                if (item.ExpiryDate <= today)
                {
                    TempData["Error"] = $"Cannot submit: Batch '{item.BatchNumber}' is expired or expires today.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var eval = EvaluateShelfLife(today, item.ManufactureDate, item.ExpiryDate, minNormalRatio, exceptionRatio);
                if (eval.Status == ShelfLifeCheckStatus.BelowMinimum)
                {
                    TempData["Error"] = $"Cannot submit: Batch '{item.BatchNumber}' remaining shelf life ({eval.Ratio * 100:0.#}%) is below the 1/3 minimum threshold.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }

            var now = DateTime.UtcNow;
            receipt.Status = DocumentStatus.PendingApproval;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = receipt.Id,
                FromStatus = DocumentStatus.Draft.ToString(),
                ToStatus = DocumentStatus.PendingApproval.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = "Submitted for Facility Manager approval."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Submit",
                EntityName = nameof(StockReceipt),
                EntityId = receipt.Id.ToString(),
                Details = $"Submitted receipt {receipt.Code} for approval.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Receipt '{receipt.Code}' submitted for approval.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(int id, string? approvalNote)
        {
            if (_currentUser.IsSystemAdmin ||
                !_currentUser.IsFacilityManager ||
                _currentUser.FacilityType != FacilityType.DistributionCenter ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            await using var tx = await _context.Database.BeginTransactionAsync();

            try
            {
                var receipt = await _context.StockReceipts
                    .Include(r => r.Facility)
                    .Include(r => r.Items)
                        .ThenInclude(i => i.Product)
                    .FirstOrDefaultAsync(r => r.Id == id);

                if (receipt == null)
                {
                    return NotFound();
                }

                if (receipt.FacilityId != _currentUser.FacilityId.Value)
                {
                    return Forbid();
                }

                if (receipt.CreatedById == _currentUser.UserId)
                {
                    TempData["Error"] = "Maker-Checker violation: You cannot approve a receipt created by yourself.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (receipt.Status != DocumentStatus.PendingApproval)
                {
                    TempData["Error"] = "Only receipts pending approval can be approved.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var today = GetVietnamToday();
                var (minNormalRatio, exceptionRatio) = await LoadShelfLifeThresholdsAsync();
                var hasException = false;
                var facility = receipt.Facility!;

                foreach (var item in receipt.Items)
                {
                    var product = item.Product!;
                    if ((product.StorageType == StorageType.Chilled && !facility.HasChilledStorage) ||
                        (product.StorageType == StorageType.Frozen && !facility.HasFrozenStorage))
                    {
                        TempData["Error"] = $"Cannot approve: Product '{product.Code}' ({product.StorageType}) is incompatible with facility '{facility.Code}'.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    if (item.ExpiryDate <= today)
                    {
                        TempData["Error"] = $"Cannot approve: Batch '{item.BatchNumber}' is already expired or expires today.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    var eval = EvaluateShelfLife(today, item.ManufactureDate, item.ExpiryDate, minNormalRatio, exceptionRatio);
                    if (eval.Status == ShelfLifeCheckStatus.BelowMinimum)
                    {
                        TempData["Error"] = $"Cannot approve: Batch '{item.BatchNumber}' remaining shelf life ({eval.Ratio * 100:0.#}%) is below the 1/3 minimum threshold.";
                        return RedirectToAction(nameof(Details), new { id });
                    }

                    if (eval.Status == ShelfLifeCheckStatus.ExceptionRequired)
                    {
                        hasException = true;
                    }
                }

                if (hasException && string.IsNullOrWhiteSpace(approvalNote))
                {
                    TempData["Error"] = "An approval confirmation note is required because one or more line items have less than 2/3 remaining shelf life.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var now = DateTime.UtcNow;
                var cleanNote = string.IsNullOrWhiteSpace(approvalNote) ? null : approvalNote.Trim();

                foreach (var item in receipt.Items)
                {
                    var batch = await _context.Batches
                        .FirstOrDefaultAsync(b => b.ProductId == item.ProductId && b.BatchNumber == item.BatchNumber);

                    if (batch == null)
                    {
                        batch = new Batch
                        {
                            ProductId = item.ProductId,
                            BatchNumber = item.BatchNumber,
                            ManufactureDate = item.ManufactureDate,
                            ExpiryDate = item.ExpiryDate,
                            SupplierId = receipt.SupplierId,
                            UnitCost = item.UnitCost,
                            CreatedAt = now
                        };
                        _context.Batches.Add(batch);
                        await _context.SaveChangesAsync();
                    }

                    item.BatchId = batch.Id;

                    var stockLot = await _context.StockLots
                        .FirstOrDefaultAsync(sl => sl.FacilityId == receipt.FacilityId && sl.BatchId == batch.Id);

                    if (stockLot == null)
                    {
                        stockLot = new StockLot
                        {
                            FacilityId = receipt.FacilityId,
                            BatchId = batch.Id,
                            QuantityOnHand = 0,
                            QuantityReserved = 0
                        };
                        _context.StockLots.Add(stockLot);
                    }

                    var qtyBefore = stockLot.QuantityOnHand;
                    stockLot.QuantityOnHand += item.Quantity;
                    var qtyAfter = stockLot.QuantityOnHand;

                    _context.StockMovements.Add(new StockMovement
                    {
                        FacilityId = receipt.FacilityId,
                        ProductId = item.ProductId,
                        BatchId = batch.Id,
                        MovementType = MovementType.Receipt,
                        QuantityChange = item.Quantity,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = qtyAfter,
                        DocumentType = DocType,
                        DocumentId = receipt.Id,
                        DocumentCode = receipt.Code,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now,
                        Note = cleanNote ?? receipt.Note ?? "Supplier receipt approved"
                    });
                }

                receipt.Status = DocumentStatus.Completed;
                receipt.ApprovedById = _currentUser.UserId;
                receipt.ApprovedAt = now;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = receipt.Id,
                    FromStatus = DocumentStatus.PendingApproval.ToString(),
                    ToStatus = DocumentStatus.Completed.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = cleanNote ?? "Approved by Facility Manager."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Approve",
                    EntityName = nameof(StockReceipt),
                    EntityId = receipt.Id.ToString(),
                    Details = $"Approved receipt {receipt.Code} ({receipt.Items.Count} item(s){(hasException ? ", with <2/3 shelf-life exception" : "")}).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Receipt '{receipt.Code}' approved and stock lots updated.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict: One or more stock lots were modified concurrently while approving this receipt. Please review and try again.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Reject(int id, string? rejectionReason)
        {
            if (_currentUser.IsSystemAdmin ||
                !_currentUser.IsFacilityManager ||
                _currentUser.FacilityType != FacilityType.DistributionCenter ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var receipt = await _context.StockReceipts
                .FirstOrDefaultAsync(r => r.Id == id);

            if (receipt == null)
            {
                return NotFound();
            }

            if (receipt.FacilityId != _currentUser.FacilityId.Value)
            {
                return Forbid();
            }

            if (receipt.CreatedById == _currentUser.UserId)
            {
                TempData["Error"] = "Maker-Checker violation: You cannot reject a receipt created by yourself.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (receipt.Status != DocumentStatus.PendingApproval)
            {
                TempData["Error"] = "Only receipts pending approval can be rejected.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (string.IsNullOrWhiteSpace(rejectionReason))
            {
                TempData["Error"] = "Please provide a reason for rejecting this receipt.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var now = DateTime.UtcNow;
            var cleanReason = rejectionReason.Trim();

            receipt.Status = DocumentStatus.Rejected;
            receipt.ApprovedById = _currentUser.UserId;
            receipt.ApprovedAt = now;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = receipt.Id,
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
                EntityName = nameof(StockReceipt),
                EntityId = receipt.Id.ToString(),
                Details = $"Rejected receipt {receipt.Code}: {cleanReason}",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Receipt '{receipt.Code}' has been rejected.";
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
