using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Roles = $"{AppRoles.SystemAdmin},{AppRoles.Accountant}")]
    public class AuditLogsController : Controller
    {
        private readonly AppDbContext _context;

        public AuditLogsController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index(
            string activeTab = "audit",
            string? entityName = null,
            string? auditSearch = null,
            int? facilityId = null,
            MovementType? movementType = null,
            string? movementSearch = null)
        {
            var normalizedTab = string.Equals(activeTab, "movements", StringComparison.OrdinalIgnoreCase)
                ? "movements"
                : "audit";

            // Tab 1: System Audit Logs (Latest 100)
            var auditQuery = _context.AuditLogs
                .AsNoTracking()
                .Include(a => a.User)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(entityName))
            {
                var ent = entityName.Trim();
                auditQuery = auditQuery.Where(a => a.EntityName == ent);
            }

            if (!string.IsNullOrWhiteSpace(auditSearch))
            {
                var term = auditSearch.Trim();
                auditQuery = auditQuery.Where(a =>
                    a.Action.Contains(term) ||
                    a.EntityName.Contains(term) ||
                    (a.Details != null && a.Details.Contains(term)) ||
                    (a.User != null && (a.User.FullName.Contains(term) || (a.User.Email != null && a.User.Email.Contains(term)))));
            }

            var auditLogs = await auditQuery
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.Id)
                .Take(100)
                .ToListAsync();

            // Tab 2: Global Stock Card Ledger (Latest 100)
            var moveQuery = _context.StockMovements
                .AsNoTracking()
                .Include(m => m.Facility)
                .Include(m => m.Product)
                .Include(m => m.Batch)
                .Include(m => m.CreatedBy)
                .AsQueryable();

            if (facilityId.HasValue)
            {
                moveQuery = moveQuery.Where(m => m.FacilityId == facilityId.Value);
            }

            if (movementType.HasValue)
            {
                moveQuery = moveQuery.Where(m => m.MovementType == movementType.Value);
            }

            if (!string.IsNullOrWhiteSpace(movementSearch))
            {
                var term = movementSearch.Trim();
                moveQuery = moveQuery.Where(m =>
                    m.DocumentCode.Contains(term) ||
                    (m.Product != null && (m.Product.Code.Contains(term) || m.Product.Name.Contains(term))) ||
                    (m.Batch != null && m.Batch.BatchNumber.Contains(term)));
            }

            var movements = await moveQuery
                .OrderByDescending(m => m.CreatedAt)
                .ThenByDescending(m => m.Id)
                .Take(100)
                .ToListAsync();

            var facilities = await _context.Facilities
                .AsNoTracking()
                .OrderBy(f => f.Type)
                .ThenBy(f => f.Code)
                .Select(f => new { f.Id, Label = $"{f.Code} — {f.Name}" })
                .ToListAsync();
            ViewBag.Facilities = new SelectList(facilities, "Id", "Label", facilityId);

            var entityOptions = new[]
            {
                "Facility", "Category", "Supplier", "Product",
                "StockReceipt", "StockIssue", "TransferOrder", "Stocktake",
                "SystemSetting", "TransitTime", "User"
            };
            ViewBag.EntityNames = new SelectList(entityOptions, entityName);

            var vm = new AuditLogsIndexViewModel
            {
                ActiveTab = normalizedTab,
                SelectedEntityName = entityName,
                AuditSearch = auditSearch,
                AuditLogs = auditLogs,
                SelectedFacilityId = facilityId,
                SelectedMovementType = movementType,
                MovementSearch = movementSearch,
                StockMovements = movements
            };

            return View(vm);
        }
    }
}
