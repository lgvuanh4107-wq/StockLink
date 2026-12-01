using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using StockLink.Data;
using StockLink.Models;

namespace StockLink.Controllers
{
    [Authorize]
    public class WarehousesController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IStringLocalizer<SharedResource> _L;

        public WarehousesController(AppDbContext context, IStringLocalizer<SharedResource> localizer)
        {
            _context = context;
            _L = localizer;
        }

        // READ: danh sách
        public async Task<IActionResult> Index()
        {
            var list = await _context.Warehouses
                .Include(w => w.Inventories)
                .OrderBy(w => w.Name)
                .ToListAsync();
            return View(list);
        }

        // READ: chi tiết + tồn kho của kho
        public async Task<IActionResult> Details(int id)
        {
            var warehouse = await _context.Warehouses
                .Include(w => w.Inventories).ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(w => w.Id == id);
            if (warehouse == null) return NotFound();
            return View(warehouse);
        }

        // CREATE
        [Authorize(Roles = AppRoles.Admin)]
        [HttpGet]
        public IActionResult Create() => View();

        [Authorize(Roles = AppRoles.Admin)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Warehouse warehouse)
        {
            if (!ModelState.IsValid) return View(warehouse);

            _context.Warehouses.Add(warehouse);
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã thêm kho mới."].Value;
            return RedirectToAction(nameof(Index));
        }

        // UPDATE
        [Authorize(Roles = AppRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var warehouse = await _context.Warehouses.FindAsync(id);
            if (warehouse == null) return NotFound();
            return View(warehouse);
        }

        [Authorize(Roles = AppRoles.Admin)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Warehouse warehouse)
        {
            var existing = await _context.Warehouses.FindAsync(warehouse.Id);
            if (existing == null) return NotFound();
            if (!ModelState.IsValid) return View(warehouse);

            existing.Name = warehouse.Name;
            existing.Address = warehouse.Address;
            existing.Phone = warehouse.Phone;
            await _context.SaveChangesAsync();
            TempData["Success"] = _L["Đã cập nhật kho."].Value;
            return RedirectToAction(nameof(Index));
        }

        // DELETE
        [Authorize(Roles = AppRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Delete(int id)
        {
            var warehouse = await _context.Warehouses
                .Include(w => w.Inventories)
                .FirstOrDefaultAsync(w => w.Id == id);
            if (warehouse == null) return NotFound();
            return View(warehouse);
        }

        [Authorize(Roles = AppRoles.Admin)]
        [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var warehouse = await _context.Warehouses.FindAsync(id);
            if (warehouse != null)
            {
                _context.Warehouses.Remove(warehouse);
                await _context.SaveChangesAsync();
                TempData["Success"] = _L["Đã xóa kho."].Value;
            }
            return RedirectToAction(nameof(Index));
        }
    }
}