using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.Services;

namespace StockLink.Controllers
{
    [Authorize]
    public class ProductsController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public ProductsController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        private async Task LoadCategoriesAsync(int? selected = null)
        {
            ViewBag.Categories = new SelectList(
                await _context.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
                "Id",
                "Name",
                selected);
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Index(
            string? search,
            int? categoryId,
            StorageType? storageType,
            bool? isActive)
        {
            var query = _context.Products
                .AsNoTracking()
                .Include(p => p.Category)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(p =>
                    p.Code.Contains(term) ||
                    p.Name.Contains(term) ||
                    (p.Barcode != null && p.Barcode.Contains(term)));
            }

            if (categoryId.HasValue)
            {
                query = query.Where(p => p.CategoryId == categoryId.Value);
            }

            if (storageType.HasValue)
            {
                query = query.Where(p => p.StorageType == storageType.Value);
            }

            if (isActive.HasValue)
            {
                query = query.Where(p => p.IsActive == isActive.Value);
            }

            await LoadCategoriesAsync(categoryId);
            ViewData["Search"] = search;
            ViewData["SelectedCategoryId"] = categoryId;
            ViewData["SelectedStorageType"] = storageType;
            ViewData["SelectedIsActive"] = isActive;

            var products = await query
                .OrderBy(p => p.Code)
                .ToListAsync();

            return View(products);
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Details(int id)
        {
            var product = await _context.Products
                .AsNoTracking()
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (product == null)
            {
                return NotFound();
            }

            var lotsQuery = _context.StockLots
                .AsNoTracking()
                .Include(sl => sl.Facility)
                .Include(sl => sl.Batch)
                .Where(sl => sl.Batch != null && sl.Batch.ProductId == id);

            if (!_currentUser.IsChainWideRole && _currentUser.FacilityId.HasValue)
            {
                var scopedFacilityId = _currentUser.FacilityId.Value;
                lotsQuery = lotsQuery.Where(sl => sl.FacilityId == scopedFacilityId);
            }

            ViewData["StockLots"] = await lotsQuery
                .OrderBy(sl => sl.Facility!.Code)
                .ThenBy(sl => sl.Batch!.ExpiryDate)
                .ToListAsync();

            return View(product);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadCategoriesAsync();
            return View(new Product
            {
                StandardShelfLifeDays = 180,
                ExpiryWarningDays = 45,
                IsActive = true
            });
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Product product)
        {
            product.Code = (product.Code ?? string.Empty).Trim().ToUpperInvariant();
            product.Barcode = string.IsNullOrWhiteSpace(product.Barcode) ? null : product.Barcode.Trim();
            product.Name = (product.Name ?? string.Empty).Trim();
            product.Unit = (product.Unit ?? string.Empty).Trim();

            if (await _context.Products.AnyAsync(p => p.Code == product.Code))
            {
                ModelState.AddModelError(nameof(Product.Code), "Product code already exists.");
            }

            if (product.StandardShelfLifeDays > 0 && product.ExpiryWarningDays > product.StandardShelfLifeDays)
            {
                ModelState.AddModelError(
                    nameof(Product.ExpiryWarningDays),
                    "Expiry warning days cannot exceed standard shelf life days.");
            }

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync(product.CategoryId);
                return View(product);
            }

            _context.Products.Add(product);
            await _context.SaveChangesAsync();

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(Product),
                EntityId = product.Id.ToString(),
                Details = $"Created product {product.Code} ({product.Name}, {product.StorageType}, Cost={product.ReferenceCost:N0} VND).",
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Product '{product.Code}' created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null)
            {
                return NotFound();
            }

            await LoadCategoriesAsync(product.CategoryId);
            return View(product);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Product product)
        {
            var existing = await _context.Products.FindAsync(product.Id);
            if (existing == null)
            {
                return NotFound();
            }

            product.Code = (product.Code ?? string.Empty).Trim().ToUpperInvariant();
            product.Barcode = string.IsNullOrWhiteSpace(product.Barcode) ? null : product.Barcode.Trim();
            product.Name = (product.Name ?? string.Empty).Trim();
            product.Unit = (product.Unit ?? string.Empty).Trim();

            if (await _context.Products.AnyAsync(p => p.Code == product.Code && p.Id != product.Id))
            {
                ModelState.AddModelError(nameof(Product.Code), "Product code already exists.");
            }

            if (product.StandardShelfLifeDays > 0 && product.ExpiryWarningDays > product.StandardShelfLifeDays)
            {
                ModelState.AddModelError(
                    nameof(Product.ExpiryWarningDays),
                    "Expiry warning days cannot exceed standard shelf life days.");
            }

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync(product.CategoryId);
                return View(product);
            }

            existing.Code = product.Code;
            existing.Barcode = product.Barcode;
            existing.Name = product.Name;
            existing.CategoryId = product.CategoryId;
            existing.Unit = product.Unit;
            existing.StorageType = product.StorageType;
            existing.StandardShelfLifeDays = product.StandardShelfLifeDays;
            existing.ExpiryWarningDays = product.ExpiryWarningDays;
            existing.ReferenceCost = product.ReferenceCost;
            existing.IsActive = product.IsActive;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(Product),
                EntityId = existing.Id.ToString(),
                Details = $"Updated product {existing.Code} ({existing.Name}, {existing.StorageType}, Cost={existing.ReferenceCost:N0} VND, Active={existing.IsActive}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Product '{existing.Code}' updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null)
            {
                return NotFound();
            }

            product.IsActive = !product.IsActive;
            var actionLabel = product.IsActive ? "Activate" : "Deactivate";

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = actionLabel,
                EntityName = nameof(Product),
                EntityId = product.Id.ToString(),
                Details = $"{(product.IsActive ? "Reactivated" : "Deactivated")} product {product.Code} ({product.Name}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Product '{product.Code}' has been {(product.IsActive ? "activated" : "deactivated")}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
