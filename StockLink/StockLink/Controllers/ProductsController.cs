using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;

namespace StockLink.Controllers
{
    [Authorize]
    public class ProductsController : Controller
    {
        private readonly AppDbContext _context;

        public ProductsController(AppDbContext context)
        {
            _context = context;
        }

        private async Task LoadCategoriesAsync(int? selected = null)
        {
            ViewBag.Categories = new SelectList(
                await _context.Categories.OrderBy(c => c.Name).ToListAsync(),
                "Id",
                "Name",
                selected);
        }

        public async Task<IActionResult> Index()
        {
            var products = await _context.Products
                .Include(p => p.Category)
                .OrderBy(p => p.Code)
                .ToListAsync();
            return View(products);
        }

        public async Task<IActionResult> Details(int id)
        {
            var product = await _context.Products
                .Include(p => p.Category)
                .Include(p => p.Batches)
                    .ThenInclude(b => b.StockLots)
                        .ThenInclude(sl => sl.Facility)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (product == null) return NotFound();
            return View(product);
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadCategoriesAsync();
            return View(new Product());
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Product product)
        {
            if (await _context.Products.AnyAsync(p => p.Code == product.Code))
                ModelState.AddModelError(nameof(Product.Code), "Product code already exists.");

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync(product.CategoryId);
                return View(product);
            }

            _context.Products.Add(product);
            await _context.SaveChangesAsync();
            TempData["Success"] = "Product created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null) return NotFound();
            await LoadCategoriesAsync(product.CategoryId);
            return View(product);
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Product product)
        {
            var existing = await _context.Products.FindAsync(product.Id);
            if (existing == null) return NotFound();

            if (await _context.Products.AnyAsync(p => p.Code == product.Code && p.Id != product.Id))
                ModelState.AddModelError(nameof(Product.Code), "Product code already exists.");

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

            await _context.SaveChangesAsync();
            TempData["Success"] = "Product updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpGet]
        public async Task<IActionResult> Delete(int id)
        {
            var product = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (product == null) return NotFound();
            return View(product);
        }

        [Authorize(Roles = AppRoles.SupplyChainManager)]
        [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product != null)
            {
                product.IsActive = false;
                await _context.SaveChangesAsync();
                TempData["Success"] = "Product deactivated successfully.";
            }
            return RedirectToAction(nameof(Index));
        }
    }
}
