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
                FacilityCount = await _context.Facilities.CountAsync(f => f.IsActive),
                ProductCount = await _context.Products.CountAsync(p => p.IsActive),
                SupplierCount = await _context.Suppliers.CountAsync(s => s.IsActive),
                TotalQuantityOnHand = await _context.StockLots.SumAsync(l => (int?)l.QuantityOnHand) ?? 0
            };

            return View(model);
        }
    }
}
