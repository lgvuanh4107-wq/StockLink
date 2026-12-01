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
    public class InventoryController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IStringLocalizer<SharedResource> _L;

        public InventoryController(AppDbContext context, IStringLocalizer<SharedResource> localizer)
        {
            _context = context;
            _L = localizer;
        }

        private async Task LoadListsAsync(int? warehouseId = null, int? productId = null)
        {
            ViewBag.Warehouses = new SelectList(
                await _context.Warehouses.OrderBy(w => w.Name).ToListAsync(), "Id", "Name", warehouseId);

            var products = await _context.Products
                .OrderBy(p => p.Code)
                .Select(p => new { p.Id, Label = p.Code + " - " + p.Name })
                .ToListAsync();
            ViewBag.Products = new SelectList(products, "Id", "Label", productId);
        }

        // READ: danh sách tồn kho (lọc theo kho)
        public async Task<IActionResult> Index(int? warehouseId)
        {
            var query = _context.Inventories
                .Include(i => i.Warehouse)
                .Include(i => i.Product)
                .AsQueryable();

            if (warehouseId.HasValue)
                query = query.Where(i => i.WarehouseId == warehouseId);

            ViewBag.Warehouses = new SelectList(
                await _context.Warehouses.OrderBy(w => w.Name).ToListAsync(), "Id", "Name", warehouseId);
            ViewBag.WarehouseId = warehouseId;

            var list = await query
                .OrderBy(i => i.Warehouse!.Name).ThenBy(i => i.Product!.Code)
                .ToListAsync();
            return View(list);
        }

        // CREATE (Admin, Manager)
        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadListsAsync();
            return View(new InventoryItem());
        }

        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(InventoryItem item)
        {
            if (await _context.Inventories.AnyAsync(i =>
                    i.WarehouseId == item.WarehouseId && i.ProductId == item.ProductId))
                ModelState.AddModelError(string.Empty, _L["Sản phẩm này đã có trong kho, hãy dùng chức năng Cập nhật số lượng."].Value);

            if (!ModelState.IsValid)
            {
                await LoadListsAsync(item.WarehouseId, item.ProductId);
                return View(item);
            }

            _context.Inventories.Add(item);
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã thêm sản phẩm vào kho."].Value;
            return RedirectToAction(nameof(Index));
        }

        // UPDATE số lượng (cả 3 vai trò)
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var item = await _context.Inventories
                .Include(i => i.Warehouse).Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id);
            if (item == null) return NotFound();
            return View(item);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, int quantity)
        {
            var item = await _context.Inventories
                .Include(i => i.Warehouse).Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id);
            if (item == null) return NotFound();

            if (quantity < 0)
            {
                ModelState.AddModelError(string.Empty, _L["Số lượng phải từ 0 trở lên."].Value);
                return View(item);
            }

            item.Quantity = quantity;
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã cập nhật số lượng tồn kho."].Value;
            return RedirectToAction(nameof(Index));
        }

        // DELETE (Admin, Manager)
        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpGet]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await _context.Inventories
                .Include(i => i.Warehouse).Include(i => i.Product)
                .FirstOrDefaultAsync(i => i.Id == id);
            if (item == null) return NotFound();
            return View(item);
        }

        [Authorize(Roles = AppRoles.AdminOrManager)]
        [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var item = await _context.Inventories.FindAsync(id);
            if (item != null)
            {
                _context.Inventories.Remove(item);
                await _context.SaveChangesAsync();
                TempData["Success"] = _L["Đã xóa dòng tồn kho."].Value;
            }
            return RedirectToAction(nameof(Index));
        }
    }
}