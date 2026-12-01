using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using StockLink.Data;
using StockLink.Models;

namespace StockLink.Controllers
{
    [Authorize]
    public class ProductsController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IStringLocalizer<SharedResource> _L;

        public ProductsController(AppDbContext context, IStringLocalizer<SharedResource> localizer)
        {
            _context = context;
            _L = localizer;
        }

        private async Task LoadCategoriesAsync(int? selected = null)
        {
            ViewBag.Categories = new SelectList(
                await _context.Categories.OrderBy(c => c.Name).ToListAsync(), "Id", "Name", selected);
        }

        // READ: danh sách
        public async Task<IActionResult> Index()
        {
            var list = await _context.Products
                .Include(p => p.Category)
                .OrderBy(p => p.Code)
                .ToListAsync();
            return View(list);
        }

        // READ: chi tiết
        public async Task<IActionResult> Details(int id)
        {
            var product = await _context.Products
                .Include(p => p.Category)
                .Include(p => p.Inventories).ThenInclude(i => i.Warehouse)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (product == null) return NotFound();
            return View(product);
        }

        // CREATE
        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadCategoriesAsync();
            return View(new Product());
        }

        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Product product)
        {
            if (await _context.Products.AnyAsync(p => p.Code == product.Code))
                ModelState.AddModelError(nameof(Product.Code), _L["Mã sản phẩm đã tồn tại"].Value);

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync(product.CategoryId);
                return View(product);
            }

            _context.Products.Add(product);
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã thêm sản phẩm mới."].Value;
            return RedirectToAction(nameof(Index));
        }

        // UPDATE
        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null) return NotFound();
            await LoadCategoriesAsync(product.CategoryId);
            return View(product);
        }

        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Product product)
        {
            var existing = await _context.Products.FindAsync(product.Id);
            if (existing == null) return NotFound();

            if (await _context.Products.AnyAsync(p => p.Code == product.Code && p.Id != product.Id))
                ModelState.AddModelError(nameof(Product.Code), _L["Mã sản phẩm đã tồn tại"].Value);

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync(product.CategoryId);
                return View(product);
            }

            existing.Code = product.Code;
            existing.Name = product.Name;
            existing.Unit = product.Unit;
            existing.Price = product.Price;
            existing.CategoryId = product.CategoryId;
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã cập nhật sản phẩm."].Value;
            return RedirectToAction(nameof(Index));
        }

        // DELETE
        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpGet]
        public async Task<IActionResult> Delete(int id)
        {
            var product = await _context.Products
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (product == null) return NotFound();
            return View(product);
        }

        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product != null)
            {
                _context.Products.Remove(product);
                await _context.SaveChangesAsync();
                TempData["Success"] = _L["Đã xóa sản phẩm."].Value;
            }
            return RedirectToAction(nameof(Index));
        }
    }
}