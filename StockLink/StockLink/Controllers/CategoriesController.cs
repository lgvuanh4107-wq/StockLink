using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class CategoriesController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public CategoriesController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Index(string? search)
        {
            var query = _context.Categories.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(c => c.Name.Contains(term));
            }

            ViewData["Search"] = search;

            var list = await query
                .OrderBy(c => c.Name)
                .Select(c => new CategoryRowViewModel
                {
                    Id = c.Id,
                    Name = c.Name,
                    Description = c.Description,
                    ProductCount = c.Products.Count
                })
                .ToListAsync();

            return View(list);
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Details(int id)
        {
            var category = await _context.Categories
                .AsNoTracking()
                .Include(c => c.Products.OrderBy(p => p.Code))
                .FirstOrDefaultAsync(c => c.Id == id);

            if (category == null)
            {
                return NotFound();
            }

            return View(category);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public IActionResult Create()
        {
            return View(new Category());
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Category category)
        {
            category.Name = (category.Name ?? string.Empty).Trim();
            category.Description = string.IsNullOrWhiteSpace(category.Description) ? null : category.Description.Trim();

            if (await _context.Categories.AnyAsync(c => c.Name == category.Name))
            {
                ModelState.AddModelError(nameof(Category.Name), "A category with this name already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(category);
            }

            _context.Categories.Add(category);
            await _context.SaveChangesAsync();

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(Category),
                EntityId = category.Id.ToString(),
                Details = $"Created category '{category.Name}'.",
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Category '{category.Name}' created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var category = await _context.Categories.FindAsync(id);
            if (category == null)
            {
                return NotFound();
            }

            return View(category);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Category category)
        {
            var existing = await _context.Categories.FindAsync(category.Id);
            if (existing == null)
            {
                return NotFound();
            }

            category.Name = (category.Name ?? string.Empty).Trim();
            category.Description = string.IsNullOrWhiteSpace(category.Description) ? null : category.Description.Trim();

            if (await _context.Categories.AnyAsync(c => c.Name == category.Name && c.Id != category.Id))
            {
                ModelState.AddModelError(nameof(Category.Name), "A category with this name already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(category);
            }

            existing.Name = category.Name;
            existing.Description = category.Description;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(Category),
                EntityId = existing.Id.ToString(),
                Details = $"Updated category '{existing.Name}'.",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Category '{existing.Name}' updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var category = await _context.Categories.FindAsync(id);
            if (category == null)
            {
                return NotFound();
            }

            var linkedProductCount = await _context.Products.CountAsync(p => p.CategoryId == id);
            if (linkedProductCount > 0)
            {
                TempData["Error"] = $"Cannot delete category '{category.Name}' because {linkedProductCount} product(s) are linked to it.";
                return RedirectToAction(nameof(Index));
            }

            var linkedStocktakeCount = await _context.Stocktakes.CountAsync(s => s.CategoryId == id);
            if (linkedStocktakeCount > 0)
            {
                TempData["Error"] = $"Cannot delete category '{category.Name}' because it is referenced by {linkedStocktakeCount} stocktake document(s).";
                return RedirectToAction(nameof(Index));
            }

            var deletedName = category.Name;
            var deletedId = category.Id.ToString();

            _context.Categories.Remove(category);
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Delete",
                EntityName = nameof(Category),
                EntityId = deletedId,
                Details = $"Deleted category '{deletedName}'.",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Category '{deletedName}' deleted successfully.";
            return RedirectToAction(nameof(Index));
        }
    }
}
