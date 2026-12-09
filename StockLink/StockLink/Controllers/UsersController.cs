using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Policy = "AdminOnly")]
    public class UsersController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public UsersController(UserManager<ApplicationUser> userManager, AppDbContext context, ICurrentUserService currentUser)
        {
            _userManager = userManager;
            _context = context;
            _currentUser = currentUser;
        }

        private static bool RequiresFacility(string role) =>
            role == AppRoles.FacilityManager || role == AppRoles.WarehouseStaff;

        private async Task<SelectList> FacilityListAsync(int? selected)
        {
            var items = await _context.Facilities.AsNoTracking()
                .Where(f => f.IsActive || f.Id == selected)
                .OrderBy(f => f.Type).ThenBy(f => f.Code)
                .Select(f => new { f.Id, Label = f.Code + " — " + f.Name })
                .ToListAsync();
            return new SelectList(items, "Id", "Label", selected);
        }

        private async Task PopulateFormAsync(UserFormViewModel vm)
        {
            vm.Roles = new SelectList(AppRoles.All, vm.Role);
            vm.Facilities = await FacilityListAsync(vm.FacilityId);
        }

        public async Task<IActionResult> Index(string? search, string? role, int? facilityId, bool? isActive)
        {
            var query = _userManager.Users.AsNoTracking().Include(u => u.Facility).AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(u => u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term)));
            }
            if (facilityId.HasValue) query = query.Where(u => u.FacilityId == facilityId);
            if (isActive.HasValue) query = query.Where(u => u.IsActive == isActive);

            if (!string.IsNullOrWhiteSpace(role))
            {
                var inRole = await _userManager.GetUsersInRoleAsync(role);
                var ids = inRole.Select(u => u.Id).ToList();
                query = query.Where(u => ids.Contains(u.Id));
            }

            var users = await query.OrderBy(u => u.FullName).ThenBy(u => u.Email).ToListAsync();

            var rows = new List<UserRowViewModel>();
            foreach (var u in users)
            {
                var roles = await _userManager.GetRolesAsync(u);
                rows.Add(new UserRowViewModel
                {
                    Id = u.Id,
                    FullName = u.FullName,
                    Email = u.Email ?? string.Empty,
                    Roles = string.Join(", ", roles),
                    FacilityName = u.Facility?.Name ?? "Chain-Wide",
                    IsActive = u.IsActive,
                    IsSelf = u.Id == _currentUser.UserId
                });
            }

            return View(new UsersIndexViewModel
            {
                Search = search,
                Role = role,
                FacilityId = facilityId,
                IsActive = isActive,
                Users = rows,
                Facilities = await FacilityListAsync(facilityId)
            });
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var vm = new UserFormViewModel { Role = AppRoles.WarehouseStaff };
            await PopulateFormAsync(vm);
            return View(vm);
        }

        private void ValidateRoleFacility(UserFormViewModel model)
        {
            if (string.IsNullOrEmpty(model.Role)) return;

            if (!AppRoles.All.Contains(model.Role))
            {
                ModelState.AddModelError(nameof(model.Role), "Invalid role.");
            }
            else if (RequiresFacility(model.Role) && !model.FacilityId.HasValue)
            {
                ModelState.AddModelError(nameof(model.FacilityId), $"{model.Role} must be assigned to a facility.");
            }
            else if (!RequiresFacility(model.Role) && model.FacilityId.HasValue)
            {
                // Chain-wide roles never carry a facility; clear it automatically.
                model.FacilityId = null;
                ModelState.Remove(nameof(model.FacilityId));
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UserFormViewModel model)
        {
            if (string.IsNullOrWhiteSpace(model.Password))
            {
                ModelState.AddModelError(nameof(model.Password), "Password is required.");
            }
            ValidateRoleFacility(model);

            if (model.FacilityId.HasValue &&
                !await _context.Facilities.AnyAsync(f => f.Id == model.FacilityId && f.IsActive))
            {
                ModelState.AddModelError(nameof(model.FacilityId), "Selected facility is invalid or inactive.");
            }

            var email = model.Email?.Trim() ?? string.Empty;
            if (ModelState.IsValid && await _userManager.FindByEmailAsync(email) != null)
            {
                ModelState.AddModelError(nameof(model.Email), "A user with this email already exists.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateFormAsync(model);
                return View(model);
            }

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = model.FullName.Trim(),
                FacilityId = model.FacilityId,
                IsActive = model.IsActive
            };

            var create = await _userManager.CreateAsync(user, model.Password!);
            if (!create.Succeeded)
            {
                foreach (var e in create.Errors) ModelState.AddModelError(nameof(model.Password), e.Description);
                await PopulateFormAsync(model);
                return View(model);
            }

            var addRole = await _userManager.AddToRoleAsync(user, model.Role);
            if (!addRole.Succeeded)
            {
                await _userManager.DeleteAsync(user);
                foreach (var e in addRole.Errors) ModelState.AddModelError(nameof(model.Role), e.Description);
                await PopulateFormAsync(model);
                return View(model);
            }

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Create",
                EntityName = nameof(ApplicationUser),
                EntityId = user.Id,
                Details = $"Created user {user.Email} with role {model.Role}" + (user.FacilityId.HasValue ? $" at facility #{user.FacilityId}." : " (chain-wide)."),
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"User '{user.Email}' created.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null) return NotFound();

            var roles = await _userManager.GetRolesAsync(user);
            var vm = new UserFormViewModel
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                Role = roles.FirstOrDefault() ?? string.Empty,
                FacilityId = user.FacilityId,
                IsActive = user.IsActive
            };
            await PopulateFormAsync(vm);
            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, UserFormViewModel model)
        {
            if (id != model.Id) return BadRequest();

            var user = await _userManager.FindByIdAsync(id);
            if (user == null) return NotFound();

            // Email is read-only on edit.
            model.Email = user.Email ?? string.Empty;
            ModelState.Remove(nameof(model.Email));

            ValidateRoleFacility(model);

            var isSelf = user.Id == _currentUser.UserId;
            if (isSelf && !model.IsActive)
            {
                ModelState.AddModelError(nameof(model.IsActive), "You cannot deactivate your own account.");
            }
            if (isSelf && model.Role != AppRoles.SystemAdmin)
            {
                ModelState.AddModelError(nameof(model.Role), "You cannot change your own administrator role.");
            }

            if (model.FacilityId.HasValue &&
                !await _context.Facilities.AnyAsync(f => f.Id == model.FacilityId && (f.IsActive || f.Id == user.FacilityId)))
            {
                ModelState.AddModelError(nameof(model.FacilityId), "Selected facility is invalid.");
            }

            if (!ModelState.IsValid)
            {
                await PopulateFormAsync(model);
                return View(model);
            }

            user.FullName = model.FullName.Trim();
            user.FacilityId = model.FacilityId;
            user.IsActive = model.IsActive;

            var update = await _userManager.UpdateAsync(user);
            if (!update.Succeeded)
            {
                foreach (var e in update.Errors) ModelState.AddModelError(string.Empty, e.Description);
                await PopulateFormAsync(model);
                return View(model);
            }

            var currentRoles = await _userManager.GetRolesAsync(user);
            if (!currentRoles.Contains(model.Role) || currentRoles.Count != 1)
            {
                await _userManager.RemoveFromRolesAsync(user, currentRoles);
                await _userManager.AddToRoleAsync(user, model.Role);
            }

            var passwordChanged = false;
            if (!string.IsNullOrWhiteSpace(model.Password))
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var reset = await _userManager.ResetPasswordAsync(user, token, model.Password);
                if (!reset.Succeeded)
                {
                    foreach (var e in reset.Errors) ModelState.AddModelError(nameof(model.Password), e.Description);
                    TempData["Error"] = "Account details were saved, but the new password was rejected.";
                    await PopulateFormAsync(model);
                    return View(model);
                }
                passwordChanged = true;
            }

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = "Update",
                EntityName = nameof(ApplicationUser),
                EntityId = user.Id,
                Details = $"Updated user {user.Email}: role={model.Role}, facility={(user.FacilityId?.ToString() ?? "none")}, active={user.IsActive}" + (passwordChanged ? ", password reset." : "."),
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"User '{user.Email}' updated.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null) return NotFound();

            if (user.Id == _currentUser.UserId)
            {
                TempData["Error"] = "You cannot deactivate your own account.";
                return RedirectToAction(nameof(Index));
            }

            user.IsActive = !user.IsActive;
            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
                return RedirectToAction(nameof(Index));
            }

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = _currentUser.UserId,
                Action = user.IsActive ? "Activate" : "Deactivate",
                EntityName = nameof(ApplicationUser),
                EntityId = user.Id,
                Details = $"{(user.IsActive ? "Activated" : "Deactivated")} user {user.Email}.",
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            TempData["Success"] = $"User '{user.Email}' is now {(user.IsActive ? "active" : "inactive")}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
