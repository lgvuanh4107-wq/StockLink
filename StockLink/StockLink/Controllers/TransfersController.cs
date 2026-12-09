using System.Globalization;
using System.Text.Json;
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
    public class TransfersController : Controller
    {
        private const string DocType = nameof(TransferOrder);

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public TransfersController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        private static DateOnly GetVietnamToday() =>
            DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        private async Task<string> GenerateTransferCodeAsync(DateOnly today)
        {
            var prefix = $"TRF-{today:yyyyMMdd}-";
            var latestCode = await _context.TransferOrders
                .AsNoTracking()
                .Where(t => t.Code.StartsWith(prefix))
                .OrderByDescending(t => t.Code)
                .Select(t => t.Code)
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

        private async Task PopulateCreateLookupsAsync(DateOnly today, int? fromId = null, int? toId = null)
        {
            var facilities = await _context.Facilities
                .AsNoTracking()
                .Where(f => f.IsActive)
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .ToListAsync();

            var facilityItems = facilities
                .Select(f => new { f.Id, Label = $"{f.Code} — {f.Name} ({f.Province})" })
                .ToList();

            ViewBag.FromFacilities = new SelectList(facilityItems, "Id", "Label", fromId);
            ViewBag.ToFacilities = new SelectList(facilityItems, "Id", "Label", toId);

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

            // Pre-compute non-expired available stock per (FacilityId, ProductId) for live UI helper
            var availRows = await _context.StockLots
                .AsNoTracking()
                .Where(sl => sl.Batch != null && sl.Batch.ExpiryDate >= today && (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                .GroupBy(sl => new { sl.FacilityId, sl.Batch!.ProductId })
                .Select(g => new
                {
                    g.Key.FacilityId,
                    g.Key.ProductId,
                    Available = g.Sum(x => x.QuantityOnHand - x.QuantityReserved)
                })
                .ToListAsync();

            var availMap = availRows.ToDictionary(
                x => $"{x.FacilityId}:{x.ProductId}",
                x => x.Available);

            ViewData["AvailabilityJson"] = JsonSerializer.Serialize(availMap);
        }

        private async Task<(bool Success, string? ErrorMessage)> ReserveFefoAndApproveAsync(
            TransferOrder order,
            DateOnly today,
            DateTime now,
            string? approvalNote)
        {
            var requestedByProduct = order.Items
                .GroupBy(i => i.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.RequestedQuantity) })
                .ToList();

            var productIds = requestedByProduct.Select(x => x.ProductId).ToList();
            var productsById = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            // Replace unallocated product rows with FEFO batch-allocated rows
            var existingItems = order.Items.ToList();
            _context.TransferOrderItems.RemoveRange(existingItems);
            order.Items.Clear();

            foreach (var req in requestedByProduct)
            {
                productsById.TryGetValue(req.ProductId, out var prod);
                var prodLabel = prod != null ? $"{prod.Code} — {prod.Name}" : $"Product #{req.ProductId}";

                var fefoLots = await _context.StockLots
                    .Include(sl => sl.Batch)
                    .Where(sl =>
                        sl.FacilityId == order.FromFacilityId &&
                        sl.Batch != null &&
                        sl.Batch.ProductId == req.ProductId &&
                        sl.Batch.ExpiryDate >= today &&
                        (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                    .OrderBy(sl => sl.Batch!.ExpiryDate)
                    .ThenBy(sl => sl.Batch!.Id)
                    .ToListAsync();

                var totalAvailable = fefoLots.Sum(sl => sl.QuantityOnHand - sl.QuantityReserved);
                if (totalAvailable < req.Quantity)
                {
                    return (false, $"Insufficient non-expired available stock at origin for '{prodLabel}'. Requested: {req.Quantity:N0}, Available: {totalAvailable:N0}.");
                }

                var remaining = req.Quantity;
                foreach (var lot in fefoLots)
                {
                    if (remaining <= 0)
                    {
                        break;
                    }

                    var avail = lot.QuantityOnHand - lot.QuantityReserved;
                    var alloc = Math.Min(remaining, avail);
                    if (alloc <= 0)
                    {
                        continue;
                    }

                    lot.QuantityReserved += alloc;
                    remaining -= alloc;

                    order.Items.Add(new TransferOrderItem
                    {
                        TransferOrderId = order.Id,
                        ProductId = req.ProductId,
                        BatchId = lot.BatchId,
                        RequestedQuantity = alloc
                    });
                }
            }

            var fromStatus = order.Status == TransferOrderStatus.Draft ? "New" : order.Status.ToString();
            order.Status = TransferOrderStatus.Approved;
            order.ApprovedById = _currentUser.UserId;
            order.ApprovedAt = now;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = order.Id,
                FromStatus = fromStatus,
                ToStatus = TransferOrderStatus.Approved.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = string.IsNullOrWhiteSpace(approvalNote)
                    ? "Approved and reserved stock lots in FEFO order."
                    : approvalNote.Trim()
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Approve",
                EntityName = nameof(TransferOrder),
                EntityId = order.Id.ToString(),
                Details = $"Approved transfer {order.Code} ({order.Items.Count} FEFO lot reservation(s), Urgent={order.IsUrgent}).",
                CreatedAt = now
            });

            return (true, null);
        }

        public async Task<IActionResult> Index(
            int? facilityId,
            TransferOrderStatus? status,
            bool? isUrgent,
            string? search)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var query = _context.TransferOrders
                .AsNoTracking()
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .Include(t => t.CreatedBy)
                .Include(t => t.Items)
                .AsQueryable();

            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
                query = query.Where(t =>
                    t.FromFacilityId == effectiveFacilityId.Value ||
                    t.ToFacilityId == effectiveFacilityId.Value);
            }
            else
            {
                effectiveFacilityId = facilityId;
                if (effectiveFacilityId.HasValue)
                {
                    query = query.Where(t =>
                        t.FromFacilityId == effectiveFacilityId.Value ||
                        t.ToFacilityId == effectiveFacilityId.Value);
                }
            }

            if (status.HasValue)
            {
                query = query.Where(t => t.Status == status.Value);
            }

            if (isUrgent.HasValue)
            {
                query = query.Where(t => t.IsUrgent == isUrgent.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(t => t.Code.Contains(term));
            }

            var orders = await query
                .OrderByDescending(t => t.IsUrgent && t.Status != TransferOrderStatus.Received && t.Status != TransferOrderStatus.Cancelled && t.Status != TransferOrderStatus.Rejected)
                .ThenByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id)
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

            var vm = new TransfersIndexViewModel
            {
                CanCreate = _currentUser.IsSupplyChainManager || _currentUser.IsFacilityManager,
                SelectedFacilityId = effectiveFacilityId,
                SelectedStatus = status,
                SelectedIsUrgent = isUrgent,
                Search = search,
                Orders = orders.Select(t => new TransferRowViewModel
                {
                    Id = t.Id,
                    Code = t.Code,
                    FromFacilityCode = t.FromFacility?.Code ?? string.Empty,
                    FromFacilityName = t.FromFacility?.Name ?? string.Empty,
                    ToFacilityCode = t.ToFacility?.Code ?? string.Empty,
                    ToFacilityName = t.ToFacility?.Name ?? string.Empty,
                    IsUrgent = t.IsUrgent,
                    Status = t.Status,
                    ItemCount = t.Items.Count,
                    TotalRequestedQty = t.Items.Sum(i => i.RequestedQuantity),
                    CarrierName = t.CarrierName,
                    VehiclePlate = t.VehiclePlate,
                    CreatedByName = t.CreatedBy?.FullName ?? string.Empty,
                    CreatedAt = t.CreatedAt
                }).ToList()
            };

            return View(vm);
        }

        public async Task<IActionResult> Details(int id)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var order = await _context.TransferOrders
                .AsNoTracking()
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .Include(t => t.CreatedBy)
                .Include(t => t.ApprovedBy)
                .Include(t => t.ShippedBy)
                .Include(t => t.ReceivedBy)
                .Include(t => t.Items)
                    .ThenInclude(i => i.Product)
                .Include(t => t.Items)
                    .ThenInclude(i => i.Batch)
                .FirstOrDefaultAsync(t => t.Id == id);

            if (order == null)
            {
                return NotFound();
            }

            if (!_currentUser.IsChainWideRole &&
                order.FromFacilityId != _currentUser.FacilityId &&
                order.ToFacilityId != _currentUser.FacilityId)
            {
                return Forbid();
            }

            var statusLogs = await _context.DocumentStatusLogs
                .AsNoTracking()
                .Include(l => l.ChangedBy)
                .Where(l => l.DocumentType == DocType && l.DocumentId == order.Id)
                .OrderByDescending(l => l.ChangedAt)
                .ThenByDescending(l => l.Id)
                .ToListAsync();

            var isFacilityOps = _currentUser.IsWarehouseStaff || _currentUser.IsFacilityManager;
            var isCreator = order.CreatedById == _currentUser.UserId;

            var canCancel =
                (_currentUser.IsSupplyChainManager &&
                    (order.Status == TransferOrderStatus.Draft ||
                     order.Status == TransferOrderStatus.PendingApproval ||
                     order.Status == TransferOrderStatus.Approved))
                || (isCreator &&
                    (order.Status == TransferOrderStatus.Draft ||
                     order.Status == TransferOrderStatus.PendingApproval));

            var vm = new TransferDetailsViewModel
            {
                Order = order,
                CanSubmit = order.Status == TransferOrderStatus.Draft && isCreator,
                CanApproveOrReject = order.Status == TransferOrderStatus.PendingApproval && _currentUser.IsSupplyChainManager,
                CanCancel = canCancel,
                CanShip = order.Status == TransferOrderStatus.Approved &&
                    isFacilityOps &&
                    _currentUser.FacilityId == order.FromFacilityId,
                CanReceive = order.Status == TransferOrderStatus.InTransit &&
                    isFacilityOps &&
                    _currentUser.FacilityId == order.ToFacilityId,
                StatusLogs = statusLogs
            };

            return View(vm);
        }

        [HttpGet]
        public async Task<IActionResult> Create(
            int? fromFacilityId = null,
            int? toFacilityId = null,
            int? productId = null,
            int? quantity = null,
            bool isUrgent = false,
            string? reason = null)
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsSupplyChainManager && !_currentUser.IsFacilityManager))
            {
                return Forbid();
            }

            var today = GetVietnamToday();

            if (_currentUser.IsFacilityManager && _currentUser.FacilityId.HasValue)
            {
                if (!fromFacilityId.HasValue && !toFacilityId.HasValue)
                {
                    toFacilityId = _currentUser.FacilityId.Value;
                }
            }

            await PopulateCreateLookupsAsync(today, fromFacilityId, toFacilityId);

            var vm = new TransferCreateViewModel
            {
                FromFacilityId = fromFacilityId ?? 0,
                ToFacilityId = toFacilityId ?? 0,
                IsUrgent = isUrgent,
                Reason = reason,
                Items = new List<TransferItemInputViewModel>
                {
                    new TransferItemInputViewModel
                    {
                        ProductId = productId ?? 0,
                        RequestedQuantity = quantity.HasValue && quantity.Value > 0 ? quantity.Value : 10
                    }
                }
            };

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(TransferCreateViewModel model, string submitAction = "Submit")
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsSupplyChainManager && !_currentUser.IsFacilityManager))
            {
                return Forbid();
            }

            var today = GetVietnamToday();

            model.Items = (model.Items ?? new List<TransferItemInputViewModel>())
                .Where(i => i.ProductId > 0 || i.RequestedQuantity > 0)
                .ToList();

            if (model.FromFacilityId <= 0)
            {
                ModelState.AddModelError(nameof(model.FromFacilityId), "Please select an origin facility.");
            }
            if (model.ToFacilityId <= 0)
            {
                ModelState.AddModelError(nameof(model.ToFacilityId), "Please select a destination facility.");
            }
            if (model.FromFacilityId > 0 && model.FromFacilityId == model.ToFacilityId)
            {
                ModelState.AddModelError(string.Empty, "Origin and destination facilities must be different.");
            }

            if (_currentUser.IsFacilityManager &&
                model.FromFacilityId != _currentUser.FacilityId &&
                model.ToFacilityId != _currentUser.FacilityId)
            {
                ModelState.AddModelError(
                    string.Empty,
                    $"Facility Managers can only create transfer orders where their assigned facility ({_currentUser.FacilityName}) is the origin or destination.");
            }

            var fromFacility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == model.FromFacilityId && f.IsActive);
            var toFacility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == model.ToFacilityId && f.IsActive);

            if (model.FromFacilityId > 0 && fromFacility == null)
            {
                ModelState.AddModelError(nameof(model.FromFacilityId), "Selected origin facility is invalid or inactive.");
            }
            if (model.ToFacilityId > 0 && toFacility == null)
            {
                ModelState.AddModelError(nameof(model.ToFacilityId), "Selected destination facility is invalid or inactive.");
            }

            if (model.Items.Count == 0)
            {
                ModelState.AddModelError(string.Empty, "Please add at least one product line.");
            }

            var productIds = model.Items.Select(i => i.ProductId).Distinct().ToList();
            var productsById = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && p.IsActive)
                .ToDictionaryAsync(p => p.Id);

            Dictionary<int, int> originAvailByProduct = new();
            if (fromFacility != null && productIds.Count > 0)
            {
                originAvailByProduct = await _context.StockLots
                    .AsNoTracking()
                    .Where(sl =>
                        sl.FacilityId == fromFacility.Id &&
                        sl.Batch != null &&
                        productIds.Contains(sl.Batch.ProductId) &&
                        sl.Batch.ExpiryDate >= today &&
                        (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                    .GroupBy(sl => sl.Batch!.ProductId)
                    .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.QuantityOnHand - x.QuantityReserved));
            }

            var seenProducts = new HashSet<int>();
            for (var idx = 0; idx < model.Items.Count; idx++)
            {
                var line = model.Items[idx];
                var lineNum = idx + 1;

                if (!productsById.TryGetValue(line.ProductId, out var product))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum}: Please select a valid active product.");
                    continue;
                }

                if (!seenProducts.Add(line.ProductId))
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Duplicate product row. Combine quantities on a single line.");
                }

                if (line.RequestedQuantity <= 0)
                {
                    ModelState.AddModelError(string.Empty, $"Line {lineNum} ({product.Code}): Requested quantity must be greater than 0.");
                }

                // Storage compatibility at destination
                if (toFacility != null)
                {
                    if (product.StorageType == StorageType.Chilled && !toFacility.HasChilledStorage)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            $"Line {lineNum} ({product.Code}): Destination '{toFacility.Code}' does not support Chilled storage.");
                    }
                    else if (product.StorageType == StorageType.Frozen && !toFacility.HasFrozenStorage)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            $"Line {lineNum} ({product.Code}): Destination '{toFacility.Code}' does not support Frozen storage.");
                    }
                }

                // Sufficient non-expired available stock at origin
                if (fromFacility != null && line.RequestedQuantity > 0)
                {
                    originAvailByProduct.TryGetValue(product.Id, out var avail);
                    if (avail < line.RequestedQuantity)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            $"Line {lineNum} ({product.Code} — {product.Name}): Origin '{fromFacility.Code}' only has {avail:N0} non-expired available {product.Unit}(s), requested {line.RequestedQuantity:N0}.");
                    }
                }
            }

            var createAndApprove = _currentUser.IsSupplyChainManager &&
                string.Equals(submitAction, "CreateAndApprove", StringComparison.OrdinalIgnoreCase);

            if (!ModelState.IsValid)
            {
                if (model.Items.Count == 0)
                {
                    model.Items.Add(new TransferItemInputViewModel { RequestedQuantity = 10 });
                }

                await PopulateCreateLookupsAsync(today, model.FromFacilityId, model.ToFacilityId);
                return View(model);
            }

            var now = DateTime.UtcNow;
            var code = await GenerateTransferCodeAsync(today);
            var cleanReason = string.IsNullOrWhiteSpace(model.Reason) ? null : model.Reason.Trim();

            if (createAndApprove)
            {
                await using var tx = await _context.Database.BeginTransactionAsync();
                try
                {
                    var order = new TransferOrder
                    {
                        Code = code,
                        FromFacilityId = model.FromFacilityId,
                        ToFacilityId = model.ToFacilityId,
                        IsUrgent = model.IsUrgent,
                        Reason = cleanReason,
                        Status = TransferOrderStatus.Draft,
                        CreatedById = _currentUser.UserId!,
                        CreatedAt = now
                    };

                    foreach (var line in model.Items)
                    {
                        order.Items.Add(new TransferOrderItem
                        {
                            ProductId = line.ProductId,
                            RequestedQuantity = line.RequestedQuantity
                        });
                    }

                    _context.TransferOrders.Add(order);
                    await _context.SaveChangesAsync();

                    var (ok, err) = await ReserveFefoAndApproveAsync(
                        order,
                        today,
                        now,
                        "Created and immediately approved by Supply Chain Manager (FEFO reserved).");

                    if (!ok)
                    {
                        await tx.RollbackAsync();
                        ModelState.AddModelError(string.Empty, err ?? "Failed to reserve stock.");
                        await PopulateCreateLookupsAsync(today, model.FromFacilityId, model.ToFacilityId);
                        return View(model);
                    }

                    await _context.SaveChangesAsync();
                    await tx.CommitAsync();

                    TempData["Success"] = $"Transfer order '{order.Code}' created, approved, and FEFO stock reserved.";
                    return RedirectToAction(nameof(Details), new { id = order.Id });
                }
                catch (DbUpdateConcurrencyException)
                {
                    await tx.RollbackAsync();
                    ModelState.AddModelError(string.Empty, "Concurrency conflict while reserving stock lots. Please retry.");
                    await PopulateCreateLookupsAsync(today, model.FromFacilityId, model.ToFacilityId);
                    return View(model);
                }
            }

            var targetStatus = string.Equals(submitAction, "Draft", StringComparison.OrdinalIgnoreCase)
                ? TransferOrderStatus.Draft
                : TransferOrderStatus.PendingApproval;

            var newOrder = new TransferOrder
            {
                Code = code,
                FromFacilityId = model.FromFacilityId,
                ToFacilityId = model.ToFacilityId,
                IsUrgent = model.IsUrgent,
                Reason = cleanReason,
                Status = targetStatus,
                CreatedById = _currentUser.UserId!,
                CreatedAt = now
            };

            foreach (var line in model.Items)
            {
                newOrder.Items.Add(new TransferOrderItem
                {
                    ProductId = line.ProductId,
                    RequestedQuantity = line.RequestedQuantity
                });
            }

            _context.TransferOrders.Add(newOrder);
            await _context.SaveChangesAsync();

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = newOrder.Id,
                FromStatus = "New",
                ToStatus = targetStatus.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = targetStatus == TransferOrderStatus.PendingApproval
                    ? "Created and submitted for Supply Chain Manager approval."
                    : "Saved as draft."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(TransferOrder),
                EntityId = newOrder.Id.ToString(),
                Details = $"Created transfer {newOrder.Code} ({fromFacility!.Code} -> {toFacility!.Code}, Urgent={newOrder.IsUrgent}, Status={targetStatus}).",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = targetStatus == TransferOrderStatus.PendingApproval
                ? $"Transfer order '{newOrder.Code}' created and submitted for approval."
                : $"Transfer order '{newOrder.Code}' saved as draft.";

            return RedirectToAction(nameof(Details), new { id = newOrder.Id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int id)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var order = await _context.TransferOrders.FirstOrDefaultAsync(t => t.Id == id);
            if (order == null)
            {
                return NotFound();
            }

            if (order.CreatedById != _currentUser.UserId)
            {
                return Forbid();
            }

            if (order.Status != TransferOrderStatus.Draft)
            {
                TempData["Error"] = "Only draft transfer orders can be submitted.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var now = DateTime.UtcNow;
            order.Status = TransferOrderStatus.PendingApproval;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = order.Id,
                FromStatus = TransferOrderStatus.Draft.ToString(),
                ToStatus = TransferOrderStatus.PendingApproval.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = "Submitted for Supply Chain Manager approval."
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Submit",
                EntityName = nameof(TransferOrder),
                EntityId = order.Id.ToString(),
                Details = $"Submitted transfer {order.Code} for approval.",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Transfer order '{order.Code}' submitted for approval.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [Authorize(Policy = "ChainWideApprove")]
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
                var order = await _context.TransferOrders
                    .Include(t => t.FromFacility)
                    .Include(t => t.ToFacility)
                    .Include(t => t.Items)
                    .FirstOrDefaultAsync(t => t.Id == id);

                if (order == null)
                {
                    return NotFound();
                }

                if (order.Status != TransferOrderStatus.PendingApproval)
                {
                    TempData["Error"] = "Only transfer orders pending approval can be approved.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var today = GetVietnamToday();
                var now = DateTime.UtcNow;

                var (ok, err) = await ReserveFefoAndApproveAsync(order, today, now, approvalNote);
                if (!ok)
                {
                    await tx.RollbackAsync();
                    TempData["Error"] = err ?? "Failed to reserve stock lots.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Transfer order '{order.Code}' approved and FEFO stock lots reserved at {order.FromFacility?.Code}.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict: Origin stock lots changed while approving. Please review and try again.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [Authorize(Policy = "ChainWideApprove")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Reject(int id, string? rejectionReason)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            var order = await _context.TransferOrders.FirstOrDefaultAsync(t => t.Id == id);
            if (order == null)
            {
                return NotFound();
            }

            if (order.Status != TransferOrderStatus.PendingApproval)
            {
                TempData["Error"] = "Only transfer orders pending approval can be rejected.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (string.IsNullOrWhiteSpace(rejectionReason))
            {
                TempData["Error"] = "Please provide a rejection reason.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var now = DateTime.UtcNow;
            var cleanReason = rejectionReason.Trim();

            order.Status = TransferOrderStatus.Rejected;
            order.ApprovedById = _currentUser.UserId;
            order.ApprovedAt = now;

            _context.DocumentStatusLogs.Add(new DocumentStatusLog
            {
                DocumentType = DocType,
                DocumentId = order.Id,
                FromStatus = TransferOrderStatus.PendingApproval.ToString(),
                ToStatus = TransferOrderStatus.Rejected.ToString(),
                ChangedById = _currentUser.UserId!,
                ChangedAt = now,
                Note = cleanReason
            });

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Reject",
                EntityName = nameof(TransferOrder),
                EntityId = order.Id.ToString(),
                Details = $"Rejected transfer {order.Code}: {cleanReason}",
                CreatedAt = now
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Transfer order '{order.Code}' rejected.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int id, string? cancelReason)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var order = await _context.TransferOrders
                    .Include(t => t.Items)
                    .FirstOrDefaultAsync(t => t.Id == id);

                if (order == null)
                {
                    return NotFound();
                }

                var isCancellableStatus =
                    order.Status == TransferOrderStatus.Draft ||
                    order.Status == TransferOrderStatus.PendingApproval ||
                    order.Status == TransferOrderStatus.Approved;

                if (!isCancellableStatus)
                {
                    TempData["Error"] = "Only Draft, Pending Approval, or Approved transfer orders can be cancelled.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                var isAllowed = _currentUser.IsSupplyChainManager ||
                    (order.CreatedById == _currentUser.UserId &&
                     (order.Status == TransferOrderStatus.Draft || order.Status == TransferOrderStatus.PendingApproval));

                if (!isAllowed)
                {
                    return Forbid();
                }

                var prevStatus = order.Status;

                // Release reserved stock if cancelling an already-Approved order
                if (prevStatus == TransferOrderStatus.Approved)
                {
                    foreach (var item in order.Items.Where(i => i.BatchId.HasValue))
                    {
                        var lot = await _context.StockLots
                            .FirstOrDefaultAsync(sl => sl.FacilityId == order.FromFacilityId && sl.BatchId == item.BatchId!.Value);

                        if (lot != null)
                        {
                            lot.QuantityReserved = Math.Max(0, lot.QuantityReserved - item.RequestedQuantity);
                        }
                    }
                }

                var now = DateTime.UtcNow;
                var cleanReason = string.IsNullOrWhiteSpace(cancelReason)
                    ? "Cancelled by user."
                    : cancelReason.Trim();

                order.Status = TransferOrderStatus.Cancelled;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = order.Id,
                    FromStatus = prevStatus.ToString(),
                    ToStatus = TransferOrderStatus.Cancelled.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = prevStatus == TransferOrderStatus.Approved
                        ? $"{cleanReason} (Reserved stock released)"
                        : cleanReason
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Cancel",
                    EntityName = nameof(TransferOrder),
                    EntityId = order.Id.ToString(),
                    Details = $"Cancelled transfer {order.Code} from {prevStatus}: {cleanReason}",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = prevStatus == TransferOrderStatus.Approved
                    ? $"Transfer order '{order.Code}' cancelled and reserved stock released."
                    : $"Transfer order '{order.Code}' cancelled.";

                return RedirectToAction(nameof(Details), new { id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict while releasing reserved stock. Please try again.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Ship(ShipTransferInputViewModel input)
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsWarehouseStaff && !_currentUser.IsFacilityManager) ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var order = await _context.TransferOrders
                    .Include(t => t.FromFacility)
                    .Include(t => t.ToFacility)
                    .Include(t => t.Items)
                        .ThenInclude(i => i.Product)
                    .Include(t => t.Items)
                        .ThenInclude(i => i.Batch)
                    .FirstOrDefaultAsync(t => t.Id == input.OrderId);

                if (order == null)
                {
                    return NotFound();
                }

                if (order.FromFacilityId != _currentUser.FacilityId.Value)
                {
                    return Forbid();
                }

                if (order.Status != TransferOrderStatus.Approved)
                {
                    TempData["Error"] = "Only Approved transfer orders can be shipped.";
                    return RedirectToAction(nameof(Details), new { id = order.Id });
                }

                var shippedByItemId = (input.Items ?? new List<ShipItemInputViewModel>())
                    .ToDictionary(x => x.ItemId, x => x.ShippedQuantity);

                var totalShipped = 0;
                foreach (var item in order.Items)
                {
                    if (!item.BatchId.HasValue)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = "Transfer order items are missing batch allocations.";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }

                    if (!shippedByItemId.TryGetValue(item.Id, out var qty))
                    {
                        qty = item.RequestedQuantity;
                    }

                    if (qty < 0 || qty > item.RequestedQuantity)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Shipped quantity for batch '{item.Batch?.BatchNumber}' must be between 0 and {item.RequestedQuantity:N0}.";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }

                    totalShipped += qty;
                }

                if (totalShipped <= 0)
                {
                    await tx.RollbackAsync();
                    TempData["Error"] = "Total shipped quantity must be greater than 0. Cancel the order if nothing can be shipped.";
                    return RedirectToAction(nameof(Details), new { id = order.Id });
                }

                var now = DateTime.UtcNow;

                foreach (var item in order.Items)
                {
                    var shippedQty = shippedByItemId.TryGetValue(item.Id, out var q) ? q : item.RequestedQuantity;
                    item.ShippedQuantity = shippedQty;

                    var lot = await _context.StockLots
                        .FirstOrDefaultAsync(sl => sl.FacilityId == order.FromFacilityId && sl.BatchId == item.BatchId!.Value);

                    if (lot == null || lot.QuantityOnHand < shippedQty)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Insufficient on-hand stock at {order.FromFacility?.Code} for batch '{item.Batch?.BatchNumber}'.";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }

                    // Release full reserved amount and deduct actual shipped quantity
                    lot.QuantityReserved = Math.Max(0, lot.QuantityReserved - item.RequestedQuantity);
                    var qtyBefore = lot.QuantityOnHand;
                    lot.QuantityOnHand -= shippedQty;
                    var qtyAfter = lot.QuantityOnHand;

                    if (shippedQty > 0)
                    {
                        _context.StockMovements.Add(new StockMovement
                        {
                            FacilityId = order.FromFacilityId,
                            ProductId = item.ProductId,
                            BatchId = item.BatchId!.Value,
                            MovementType = MovementType.TransferOut,
                            QuantityChange = -shippedQty,
                            QuantityBefore = qtyBefore,
                            QuantityAfter = qtyAfter,
                            DocumentType = DocType,
                            DocumentId = order.Id,
                            DocumentCode = order.Code,
                            CreatedById = _currentUser.UserId!,
                            CreatedAt = now,
                            Note = $"Transferred to {order.ToFacility!.Code}"
                        });
                    }
                }

                order.CarrierName = string.IsNullOrWhiteSpace(input.CarrierName) ? null : input.CarrierName.Trim();
                order.VehiclePlate = string.IsNullOrWhiteSpace(input.VehiclePlate) ? null : input.VehiclePlate.Trim().ToUpperInvariant();
                order.Status = TransferOrderStatus.InTransit;
                order.ShippedById = _currentUser.UserId;
                order.ShippedAt = now;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = order.Id,
                    FromStatus = TransferOrderStatus.Approved.ToString(),
                    ToStatus = TransferOrderStatus.InTransit.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = $"Shipped {totalShipped:N0} unit(s) to {order.ToFacility?.Code}. Carrier: {order.CarrierName ?? "-"}, Plate: {order.VehiclePlate ?? "-"}."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Ship",
                    EntityName = nameof(TransferOrder),
                    EntityId = order.Id.ToString(),
                    Details = $"Shipped transfer {order.Code} ({totalShipped:N0} units) from {order.FromFacility?.Code} to {order.ToFacility?.Code}.",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = $"Transfer order '{order.Code}' dispatched ({totalShipped:N0} units) and is now In Transit.";
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict while confirming shipment. Please review and try again.";
                return RedirectToAction(nameof(Details), new { id = input.OrderId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Receive(ReceiveTransferInputViewModel input)
        {
            if (_currentUser.IsSystemAdmin ||
                (!_currentUser.IsWarehouseStaff && !_currentUser.IsFacilityManager) ||
                !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var order = await _context.TransferOrders
                    .Include(t => t.FromFacility)
                    .Include(t => t.ToFacility)
                    .Include(t => t.Items)
                        .ThenInclude(i => i.Product)
                    .Include(t => t.Items)
                        .ThenInclude(i => i.Batch)
                    .FirstOrDefaultAsync(t => t.Id == input.OrderId);

                if (order == null)
                {
                    return NotFound();
                }

                if (order.ToFacilityId != _currentUser.FacilityId.Value)
                {
                    return Forbid();
                }

                if (order.Status != TransferOrderStatus.InTransit)
                {
                    TempData["Error"] = "Only In-Transit transfer orders can be received.";
                    return RedirectToAction(nameof(Details), new { id = order.Id });
                }

                var receiveByItemId = (input.Items ?? new List<ReceiveItemInputViewModel>())
                    .ToDictionary(x => x.ItemId, x => x);

                foreach (var item in order.Items)
                {
                    var shipped = item.ShippedQuantity ?? 0;
                    receiveByItemId.TryGetValue(item.Id, out var lineInput);
                    var received = lineInput?.ReceivedQuantity ?? shipped;
                    var reason = string.IsNullOrWhiteSpace(lineInput?.DiscrepancyReason)
                        ? null
                        : lineInput!.DiscrepancyReason!.Trim();

                    if (received < 0 || received > shipped)
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Received quantity for batch '{item.Batch?.BatchNumber}' must be between 0 and shipped quantity ({shipped:N0}).";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }

                    if (received < shipped && string.IsNullOrWhiteSpace(reason))
                    {
                        await tx.RollbackAsync();
                        TempData["Error"] = $"Discrepancy reason is required for batch '{item.Batch?.BatchNumber}' (Shipped: {shipped:N0}, Received: {received:N0}).";
                        return RedirectToAction(nameof(Details), new { id = order.Id });
                    }
                }

                var now = DateTime.UtcNow;
                var hasDiscrepancy = false;
                var totalReceived = 0;
                var totalLoss = 0;

                foreach (var item in order.Items)
                {
                    var shipped = item.ShippedQuantity ?? 0;
                    receiveByItemId.TryGetValue(item.Id, out var lineInput);
                    var received = lineInput?.ReceivedQuantity ?? shipped;
                    var reason = string.IsNullOrWhiteSpace(lineInput?.DiscrepancyReason)
                        ? null
                        : lineInput!.DiscrepancyReason!.Trim();

                    item.ReceivedQuantity = received;
                    item.DiscrepancyReason = received < shipped ? reason : null;

                    if (shipped <= 0 || !item.BatchId.HasValue)
                    {
                        continue;
                    }

                    var destLot = await _context.StockLots
                        .FirstOrDefaultAsync(sl => sl.FacilityId == order.ToFacilityId && sl.BatchId == item.BatchId.Value);

                    if (destLot == null)
                    {
                        destLot = new StockLot
                        {
                            FacilityId = order.ToFacilityId,
                            BatchId = item.BatchId.Value,
                            QuantityOnHand = 0,
                            QuantityReserved = 0
                        };
                        _context.StockLots.Add(destLot);
                    }

                    if (received > 0)
                    {
                        var qtyBefore = destLot.QuantityOnHand;
                        destLot.QuantityOnHand += received;
                        var qtyAfter = destLot.QuantityOnHand;
                        totalReceived += received;

                        _context.StockMovements.Add(new StockMovement
                        {
                            FacilityId = order.ToFacilityId,
                            ProductId = item.ProductId,
                            BatchId = item.BatchId.Value,
                            MovementType = MovementType.TransferIn,
                            QuantityChange = received,
                            QuantityBefore = qtyBefore,
                            QuantityAfter = qtyAfter,
                            DocumentType = DocType,
                            DocumentId = order.Id,
                            DocumentCode = order.Code,
                            CreatedById = _currentUser.UserId!,
                            CreatedAt = now,
                            Note = $"Received from {order.FromFacility!.Code}"
                        });
                    }

                    if (received < shipped)
                    {
                        hasDiscrepancy = true;
                        var lossQty = shipped - received;
                        totalLoss += lossQty;

                        _context.StockMovements.Add(new StockMovement
                        {
                            FacilityId = order.ToFacilityId,
                            ProductId = item.ProductId,
                            BatchId = item.BatchId.Value,
                            MovementType = MovementType.TransitLoss,
                            QuantityChange = -lossQty,
                            QuantityBefore = destLot.QuantityOnHand,
                            QuantityAfter = destLot.QuantityOnHand,
                            DocumentType = DocType,
                            DocumentId = order.Id,
                            DocumentCode = order.Code,
                            CreatedById = _currentUser.UserId!,
                            CreatedAt = now,
                            Note = $"Transit discrepancy (-{lossQty}): {item.DiscrepancyReason}"
                        });
                    }
                }

                var finalStatus = hasDiscrepancy
                    ? TransferOrderStatus.ReceivedWithDiscrepancy
                    : TransferOrderStatus.Received;

                order.Status = finalStatus;
                order.ReceivedById = _currentUser.UserId;
                order.ReceivedAt = now;

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = order.Id,
                    FromStatus = TransferOrderStatus.InTransit.ToString(),
                    ToStatus = finalStatus.ToString(),
                    ChangedById = _currentUser.UserId!,
                    ChangedAt = now,
                    Note = hasDiscrepancy
                        ? $"Received {totalReceived:N0} unit(s) with transit discrepancy (-{totalLoss:N0} lost/damaged)."
                        : $"Received full shipment ({totalReceived:N0} unit(s))."
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Receive",
                    EntityName = nameof(TransferOrder),
                    EntityId = order.Id.ToString(),
                    Details = $"Received transfer {order.Code} at {order.ToFacility?.Code} ({totalReceived:N0} received, {totalLoss:N0} transit loss, Status={finalStatus}).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                TempData["Success"] = hasDiscrepancy
                    ? $"Transfer order '{order.Code}' received with discrepancy ({totalReceived:N0} received, {totalLoss:N0} recorded as TransitLoss)."
                    : $"Transfer order '{order.Code}' received in full ({totalReceived:N0} units added to stock).";

                return RedirectToAction(nameof(Details), new { id = order.Id });
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                TempData["Error"] = "Concurrency conflict while confirming receipt. Please review and try again.";
                return RedirectToAction(nameof(Details), new { id = input.OrderId });
            }
        }
    }
}
