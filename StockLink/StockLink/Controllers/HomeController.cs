using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class HomeController : Controller
    {
        private readonly AppDbContext _context;

        public HomeController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            var model = new DashboardViewModel
            {
                WarehouseCount = await _context.Warehouses.CountAsync(),
                ProductCount = await _context.Products.CountAsync(),
                TotalQuantity = await _context.Inventories.SumAsync(i => (int?)i.Quantity) ?? 0,
                LowStock = await _context.Inventories
                    .Include(i => i.Warehouse)
                    .Include(i => i.Product)
                    .Where(i => i.Quantity < 20)
                    .OrderBy(i => i.Quantity)
                    .Take(5)
                    .ToListAsync()
            };
            return View(model);
        }
    }
}