using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;

namespace StockLink.Controllers
{
    [Authorize]
    public class SuppliersController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public SuppliersController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Index(string? search, bool? isActive)
        {
            var query = _context.Suppliers.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(s =>
                    s.Code.Contains(term) ||
                    s.Name.Contains(term) ||
                    (s.Phone != null && s.Phone.Contains(term)));
            }

            if (isActive.HasValue)
            {
                query = query.Where(s => s.IsActive == isActive.Value);
            }

            ViewData["Search"] = search;
            ViewData["SelectedIsActive"] = isActive;

            var list = await query
                .OrderBy(s => s.Code)
                .ToListAsync();

            return View(list);
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Details(int id)
        {
            var supplier = await _context.Suppliers
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == id);

            if (supplier == null)
            {
                return NotFound();
            }

            ViewData["BatchCount"] = await _context.Batches.CountAsync(b => b.SupplierId == id);
            ViewData["ReceiptCount"] = await _context.StockReceipts.CountAsync(r => r.SupplierId == id);

            return View(supplier);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public IActionResult Create()
        {
            return View(new Supplier { IsActive = true });
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Supplier supplier)
        {
            supplier.Code = (supplier.Code ?? string.Empty).Trim().ToUpperInvariant();
            supplier.Name = (supplier.Name ?? string.Empty).Trim();
            supplier.ContactName = string.IsNullOrWhiteSpace(supplier.ContactName) ? null : supplier.ContactName.Trim();
            supplier.Phone = string.IsNullOrWhiteSpace(supplier.Phone) ? null : supplier.Phone.Trim();
            supplier.Email = string.IsNullOrWhiteSpace(supplier.Email) ? null : supplier.Email.Trim();
            supplier.Address = string.IsNullOrWhiteSpace(supplier.Address) ? null : supplier.Address.Trim();

            if (await _context.Suppliers.AnyAsync(s => s.Code == supplier.Code))
            {
                ModelState.AddModelError(nameof(Supplier.Code), "Supplier code already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(supplier);
            }

            _context.Suppliers.Add(supplier);
            await _context.SaveChangesAsync();

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(Supplier),
                EntityId = supplier.Id.ToString(),
                Details = $"Created supplier {supplier.Code} ({supplier.Name}).",
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Supplier '{supplier.Code}' created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var supplier = await _context.Suppliers.FindAsync(id);
            if (supplier == null)
            {
                return NotFound();
            }

            return View(supplier);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Supplier supplier)
        {
            var existing = await _context.Suppliers.FindAsync(supplier.Id);
            if (existing == null)
            {
                return NotFound();
            }

            supplier.Code = (supplier.Code ?? string.Empty).Trim().ToUpperInvariant();
            supplier.Name = (supplier.Name ?? string.Empty).Trim();
            supplier.ContactName = string.IsNullOrWhiteSpace(supplier.ContactName) ? null : supplier.ContactName.Trim();
            supplier.Phone = string.IsNullOrWhiteSpace(supplier.Phone) ? null : supplier.Phone.Trim();
            supplier.Email = string.IsNullOrWhiteSpace(supplier.Email) ? null : supplier.Email.Trim();
            supplier.Address = string.IsNullOrWhiteSpace(supplier.Address) ? null : supplier.Address.Trim();

            if (await _context.Suppliers.AnyAsync(s => s.Code == supplier.Code && s.Id != supplier.Id))
            {
                ModelState.AddModelError(nameof(Supplier.Code), "Supplier code already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(supplier);
            }

            existing.Code = supplier.Code;
            existing.Name = supplier.Name;
            existing.ContactName = supplier.ContactName;
            existing.Phone = supplier.Phone;
            existing.Email = supplier.Email;
            existing.Address = supplier.Address;
            existing.IsActive = supplier.IsActive;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(Supplier),
                EntityId = existing.Id.ToString(),
                Details = $"Updated supplier {existing.Code} ({existing.Name}, Active={existing.IsActive}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Supplier '{existing.Code}' updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var supplier = await _context.Suppliers.FindAsync(id);
            if (supplier == null)
            {
                return NotFound();
            }

            supplier.IsActive = !supplier.IsActive;
            var actionLabel = supplier.IsActive ? "Activate" : "Deactivate";

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = actionLabel,
                EntityName = nameof(Supplier),
                EntityId = supplier.Id.ToString(),
                Details = $"{(supplier.IsActive ? "Reactivated" : "Deactivated")} supplier {supplier.Code} ({supplier.Name}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Supplier '{supplier.Code}' has been {(supplier.IsActive ? "activated" : "deactivated")}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
