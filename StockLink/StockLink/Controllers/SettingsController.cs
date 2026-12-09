using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class SettingsController : Controller
    {
        private static readonly HashSet<string> IntegerSettingKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "SafetyStockDays",
            "ReplenishmentCycleDays"
        };

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public SettingsController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        [Authorize(Policy = "ReadOnlyChainOrFacility")]
        public async Task<IActionResult> Index()
        {
            var facilities = await _context.Facilities
                .AsNoTracking()
                .Where(f => f.IsActive)
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .Select(f => new
                {
                    f.Id,
                    Label = $"{f.Code} — {f.Name}"
                })
                .ToListAsync();

            ViewBag.Facilities = new SelectList(facilities, "Id", "Label");

            var model = new SettingsIndexViewModel
            {
                Settings = await _context.SystemSettings
                    .AsNoTracking()
                    .OrderBy(s => s.Id)
                    .Select(s => new SystemSettingEditItem
                    {
                        Id = s.Id,
                        Key = s.Key,
                        Value = s.Value,
                        Description = s.Description
                    })
                    .ToListAsync(),
                TransitTimes = await _context.TransitTimes
                    .AsNoTracking()
                    .Include(t => t.FromFacility)
                    .Include(t => t.ToFacility)
                    .OrderBy(t => t.FromFacility!.Code)
                    .ThenBy(t => t.ToFacility!.Code)
                    .ToListAsync()
            };

            return View(model);
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateSettings(List<SystemSettingEditItem> settings)
        {
            if (settings == null || settings.Count == 0)
            {
                TempData["Error"] = "No settings payload received.";
                return RedirectToAction(nameof(Index));
            }

            var dbSettings = await _context.SystemSettings.ToDictionaryAsync(s => s.Id);
            var changes = new List<string>();

            foreach (var item in settings)
            {
                if (!dbSettings.TryGetValue(item.Id, out var entity))
                {
                    continue;
                }

                var raw = (item.Value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    TempData["Error"] = $"Setting '{entity.Key}' cannot be empty.";
                    return RedirectToAction(nameof(Index));
                }

                if (IntegerSettingKeys.Contains(entity.Key))
                {
                    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal) || intVal <= 0)
                    {
                        TempData["Error"] = $"Setting '{entity.Key}' must be a positive whole number.";
                        return RedirectToAction(nameof(Index));
                    }

                    raw = intVal.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var decVal) || decVal <= 0m)
                    {
                        TempData["Error"] = $"Setting '{entity.Key}' must be a positive numeric value.";
                        return RedirectToAction(nameof(Index));
                    }

                    if (entity.Key.EndsWith("Ratio", StringComparison.OrdinalIgnoreCase) && decVal > 1m)
                    {
                        TempData["Error"] = $"Setting '{entity.Key}' is a ratio and must be between 0 and 1.";
                        return RedirectToAction(nameof(Index));
                    }

                    if (entity.Key.Contains("Percent", StringComparison.OrdinalIgnoreCase) && decVal > 100m)
                    {
                        TempData["Error"] = $"Setting '{entity.Key}' is a percentage and cannot exceed 100.";
                        return RedirectToAction(nameof(Index));
                    }

                    raw = decVal.ToString("0.####", CultureInfo.InvariantCulture);
                }

                if (entity.Value != raw)
                {
                    changes.Add($"{entity.Key}: {entity.Value} -> {raw}");
                    entity.Value = raw;
                }
            }

            if (changes.Count == 0)
            {
                TempData["Success"] = "No operational setting values were changed.";
                return RedirectToAction(nameof(Index));
            }

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(SystemSetting),
                EntityId = "Batch",
                Details = $"Updated {changes.Count} setting(s): {string.Join("; ", changes)}.",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Updated {changes.Count} operational parameter(s) successfully.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> UpsertTransitTime(int fromFacilityId, int toFacilityId, decimal transitDays)
        {
            if (fromFacilityId <= 0 || toFacilityId <= 0)
            {
                TempData["Error"] = "Please select both origin and destination facilities.";
                return RedirectToAction(nameof(Index));
            }

            if (fromFacilityId == toFacilityId)
            {
                TempData["Error"] = "Origin and destination facilities must be different.";
                return RedirectToAction(nameof(Index));
            }

            if (transitDays <= 0m || transitDays > 999.99m)
            {
                TempData["Error"] = "Transit days must be greater than 0 and at most 999.99.";
                return RedirectToAction(nameof(Index));
            }

            var fromFacility = await _context.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fromFacilityId);
            var toFacility = await _context.Facilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == toFacilityId);
            if (fromFacility == null || toFacility == null)
            {
                TempData["Error"] = "Selected facility was not found.";
                return RedirectToAction(nameof(Index));
            }

            var roundedDays = Math.Round(transitDays, 2);
            var existing = await _context.TransitTimes
                .FirstOrDefaultAsync(t => t.FromFacilityId == fromFacilityId && t.ToFacilityId == toFacilityId);

            if (existing == null)
            {
                var created = new TransitTime
                {
                    FromFacilityId = fromFacilityId,
                    ToFacilityId = toFacilityId,
                    TransitDays = roundedDays
                };

                _context.TransitTimes.Add(created);
                await _context.SaveChangesAsync();

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Create",
                    EntityName = nameof(TransitTime),
                    EntityId = created.Id.ToString(),
                    Details = $"Created custom transit time {fromFacility.Code} -> {toFacility.Code}: {roundedDays:0.##} days.",
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();

                TempData["Success"] = $"Added transit time {fromFacility.Code} -> {toFacility.Code} ({roundedDays:0.##} days).";
            }
            else
            {
                var oldDays = existing.TransitDays;
                existing.TransitDays = roundedDays;

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = _currentUser.UserId,
                    Action = "Update",
                    EntityName = nameof(TransitTime),
                    EntityId = existing.Id.ToString(),
                    Details = $"Updated transit time {fromFacility.Code} -> {toFacility.Code}: {oldDays:0.##} -> {roundedDays:0.##} days.",
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();

                TempData["Success"] = $"Updated transit time {fromFacility.Code} -> {toFacility.Code} to {roundedDays:0.##} days.";
            }

            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = "ManageMasterData")]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTransitTime(int id)
        {
            var transit = await _context.TransitTimes
                .Include(t => t.FromFacility)
                .Include(t => t.ToFacility)
                .FirstOrDefaultAsync(t => t.Id == id);

            if (transit == null)
            {
                return NotFound();
            }

            var routeDesc = $"{transit.FromFacility?.Code} -> {transit.ToFacility?.Code} ({transit.TransitDays:0.##} days)";

            _context.TransitTimes.Remove(transit);
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Delete",
                EntityName = nameof(TransitTime),
                EntityId = id.ToString(),
                Details = $"Deleted custom transit time {routeDesc}.",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["Success"] = $"Removed custom transit override {routeDesc}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
