using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models.Enums;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Policy = "ReadOnlyChainOrFacility")]
    public class StockLotsController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public StockLotsController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        private static (int RemainingDays, LotExpiryStatus Status) ClassifyExpiry(
            DateOnly today,
            DateOnly expiryDate,
            int expiryWarningDays)
        {
            var remainingDays = expiryDate.DayNumber - today.DayNumber;
            if (today > expiryDate)
            {
                return (remainingDays, LotExpiryStatus.Expired);
            }

            if (remainingDays <= expiryWarningDays)
            {
                return (remainingDays, LotExpiryStatus.NearExpiry);
            }

            return (remainingDays, LotExpiryStatus.Valid);
        }

        public async Task<IActionResult> Index(
            int? facilityId,
            int? categoryId,
            StorageType? storageType,
            string? expiryStatus,
            string? search,
            bool includeZeroStock = false)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var normalizedExpiry = string.IsNullOrWhiteSpace(expiryStatus) ? "All" : expiryStatus.Trim();

            var query = _context.StockLots
                .AsNoTracking()
                .AsQueryable();

            // Strict facility scoping for non-chain-wide roles
            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
                query = query.Where(sl => sl.FacilityId == effectiveFacilityId.Value);
            }
            else
            {
                effectiveFacilityId = facilityId;
                if (effectiveFacilityId.HasValue)
                {
                    query = query.Where(sl => sl.FacilityId == effectiveFacilityId.Value);
                }
            }

            if (!includeZeroStock)
            {
                query = query.Where(sl => sl.QuantityOnHand > 0);
            }

            if (categoryId.HasValue)
            {
                query = query.Where(sl => sl.Batch!.Product!.CategoryId == categoryId.Value);
            }

            if (storageType.HasValue)
            {
                query = query.Where(sl => sl.Batch!.Product!.StorageType == storageType.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(sl =>
                    sl.Batch!.BatchNumber.Contains(term) ||
                    sl.Batch.Product!.Code.Contains(term) ||
                    sl.Batch.Product.Name.Contains(term) ||
                    (sl.Batch.Product.Barcode != null && sl.Batch.Product.Barcode.Contains(term)));
            }

            // Default FEFO sorting: ExpiryDate ASC, then Product.Name ASC
            var rawRows = await query
                .OrderBy(sl => sl.Batch!.ExpiryDate)
                .ThenBy(sl => sl.Batch!.Product!.Name)
                .Select(sl => new StockLotRowViewModel
                {
                    Id = sl.Id,
                    FacilityId = sl.FacilityId,
                    FacilityCode = sl.Facility!.Code,
                    FacilityName = sl.Facility.Name,
                    ProductId = sl.Batch!.ProductId,
                    ProductCode = sl.Batch.Product!.Code,
                    Barcode = sl.Batch.Product.Barcode,
                    ProductName = sl.Batch.Product.Name,
                    CategoryName = sl.Batch.Product.Category!.Name,
                    Unit = sl.Batch.Product.Unit,
                    StorageType = sl.Batch.Product.StorageType,
                    ExpiryWarningDays = sl.Batch.Product.ExpiryWarningDays,
                    BatchId = sl.BatchId,
                    BatchNumber = sl.Batch.BatchNumber,
                    ManufactureDate = sl.Batch.ManufactureDate,
                    ExpiryDate = sl.Batch.ExpiryDate,
                    UnitCost = sl.Batch.UnitCost,
                    QuantityOnHand = sl.QuantityOnHand,
                    QuantityReserved = sl.QuantityReserved
                })
                .ToListAsync();

            foreach (var row in rawRows)
            {
                var (remaining, status) = ClassifyExpiry(today, row.ExpiryDate, row.ExpiryWarningDays);
                row.RemainingDays = remaining;
                row.ExpiryStatus = status;
            }

            List<StockLotRowViewModel> filteredRows = normalizedExpiry switch
            {
                "Expired" => rawRows.Where(r => r.ExpiryStatus == LotExpiryStatus.Expired).ToList(),
                "NearExpiry" => rawRows.Where(r => r.ExpiryStatus == LotExpiryStatus.NearExpiry).ToList(),
                "Valid" => rawRows.Where(r => r.ExpiryStatus == LotExpiryStatus.Valid).ToList(),
                _ => rawRows
            };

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

            var categories = await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .ToListAsync();
            ViewBag.Categories = new SelectList(categories, "Id", "Name", categoryId);

            var vm = new StockLotsIndexViewModel
            {
                Today = today,
                SelectedFacilityId = effectiveFacilityId,
                SelectedCategoryId = categoryId,
                SelectedStorageType = storageType,
                SelectedExpiryStatus = normalizedExpiry,
                Search = search,
                IncludeZeroStock = includeZeroStock,
                TotalAvailableUnits = filteredRows
                    .Where(r => r.ExpiryStatus != LotExpiryStatus.Expired)
                    .Sum(r => r.QuantityAvailable),
                TotalOnHandValue = filteredRows.Sum(r => r.TotalValue),
                NearExpiryLotsCount = filteredRows.Count(r => r.QuantityOnHand > 0 && r.ExpiryStatus == LotExpiryStatus.NearExpiry),
                ExpiredLotsCount = filteredRows.Count(r => r.QuantityOnHand > 0 && r.ExpiryStatus == LotExpiryStatus.Expired),
                Lots = filteredRows
            };

            return View(vm);
        }

        public async Task<IActionResult> Details(int id)
        {
            var lot = await _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Facility)
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Product)
                        .ThenInclude(p => p!.Category)
                .Include(sl => sl.Batch)
                    .ThenInclude(b => b!.Supplier)
                .FirstOrDefaultAsync(sl => sl.Id == id);

            if (lot == null)
            {
                return NotFound();
            }

            // Strict facility data isolation: forbid cross-facility URL access
            if (!_currentUser.IsChainWideRole && lot.FacilityId != _currentUser.FacilityId)
            {
                return Forbid();
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var warningDays = lot.Batch?.Product?.ExpiryWarningDays ?? 0;
            var expiryDate = lot.Batch?.ExpiryDate ?? today;
            var (remainingDays, expiryStatus) = ClassifyExpiry(today, expiryDate, warningDays);

            var movements = await _context.StockMovements
                .AsNoTracking()
                .Include(m => m.CreatedBy)
                .Where(m => m.FacilityId == lot.FacilityId && m.BatchId == lot.BatchId)
                .OrderByDescending(m => m.CreatedAt)
                .ThenByDescending(m => m.Id)
                .ToListAsync();

            var vm = new StockLotDetailsViewModel
            {
                Lot = lot,
                Today = today,
                RemainingDays = remainingDays,
                ExpiryStatus = expiryStatus,
                Movements = movements
            };

            return View(vm);
        }
    }
}
