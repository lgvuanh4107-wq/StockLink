using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.Services;

namespace StockLink.Controllers
{
    [Authorize]
    public class FacilitiesController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public FacilitiesController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Index(string? search, FacilityType? type, bool? isActive)
        {
            var query = _context.Facilities.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(f =>
                    f.Code.Contains(term) ||
                    f.Name.Contains(term) ||
                    f.Province.Contains(term));
            }

            if (type.HasValue)
            {
                query = query.Where(f => f.Type == type.Value);
            }

            if (isActive.HasValue)
            {
                query = query.Where(f => f.IsActive == isActive.Value);
            }

            ViewData["Search"] = search;
            ViewData["SelectedType"] = type;
            ViewData["SelectedIsActive"] = isActive;

            var list = await query
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .ToListAsync();

            return View(list);
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Details(int id)
        {
            var facility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == id);

            if (facility == null)
            {
                return NotFound();
            }

            ViewData["UserCount"] = await _context.Users.CountAsync(u => u.FacilityId == id && u.IsActive);
            ViewData["StockLotCount"] = await _context.StockLots.CountAsync(sl => sl.FacilityId == id && sl.QuantityOnHand > 0);
            ViewData["OutboundTransits"] = await _context.TransitTimes
                .AsNoTracking()
                .Include(t => t.ToFacility)
                .Where(t => t.FromFacilityId == id)
                .OrderBy(t => t.TransitDays)
                .ToListAsync();

            return View(facility);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public IActionResult Create()
        {
            return View(new Facility
            {
                HasChilledStorage = true,
                HasFrozenStorage = true,
                IsActive = true
            });
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Facility facility)
        {
            facility.Code = (facility.Code ?? string.Empty).Trim().ToUpperInvariant();
            facility.Name = (facility.Name ?? string.Empty).Trim();
            facility.Province = (facility.Province ?? string.Empty).Trim();
            facility.Address = (facility.Address ?? string.Empty).Trim();

            if (await _context.Facilities.AnyAsync(f => f.Code == facility.Code))
            {
                ModelState.AddModelError(nameof(Facility.Code), "Facility code already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(facility);
            }

            _context.Facilities.Add(facility);
            await _context.SaveChangesAsync();

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(Facility),
                EntityId = facility.Id.ToString(),
                Details = $"Created facility {facility.Code} ({facility.Name}, {facility.Type}, {facility.Region}).",
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"Facility '{facility.Code}' created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var facility = await _context.Facilities.FindAsync(id);
            if (facility == null)
            {
                return NotFound();
            }

            return View(facility);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Facility facility)
        {
            var existing = await _context.Facilities.FindAsync(facility.Id);
            if (existing == null)
            {
                return NotFound();
            }

            facility.Code = (facility.Code ?? string.Empty).Trim().ToUpperInvariant();
            facility.Name = (facility.Name ?? string.Empty).Trim();
            facility.Province = (facility.Province ?? string.Empty).Trim();
            facility.Address = (facility.Address ?? string.Empty).Trim();

            if (await _context.Facilities.AnyAsync(f => f.Code == facility.Code && f.Id != facility.Id))
            {
                ModelState.AddModelError(nameof(Facility.Code), "Facility code already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(facility);
            }

            existing.Code = facility.Code;
            existing.Name = facility.Name;
            existing.Type = facility.Type;
            existing.Province = facility.Province;
            existing.Region = facility.Region;
            existing.Address = facility.Address;
            existing.HasChilledStorage = facility.HasChilledStorage;
            existing.HasFrozenStorage = facility.HasFrozenStorage;
            existing.IsActive = facility.IsActive;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(Facility),
                EntityId = existing.Id.ToString(),
                Details = $"Updated facility {existing.Code} ({existing.Name}, Active={existing.IsActive}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Facility '{existing.Code}' updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var facility = await _context.Facilities.FindAsync(id);
            if (facility == null)
            {
                return NotFound();
            }

            facility.IsActive = !facility.IsActive;
            var actionLabel = facility.IsActive ? "Activate" : "Deactivate";

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = actionLabel,
                EntityName = nameof(Facility),
                EntityId = facility.Id.ToString(),
                Details = $"{(facility.IsActive ? "Reactivated" : "Deactivated")} facility {facility.Code} ({facility.Name}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Facility '{facility.Code}' has been {(facility.IsActive ? "activated" : "deactivated")}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
