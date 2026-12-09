using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Models;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Roles = AppRoles.SystemAdmin)]
    public class UsersController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public UsersController(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task<IActionResult> Index()
        {
            var users = await _userManager.Users
                .Include(u => u.Facility)
                .OrderBy(u => u.Email)
                .ToListAsync();

            var rows = new List<UserRowViewModel>();
            foreach (var u in users)
            {
                var roles = await _userManager.GetRolesAsync(u);
                rows.Add(new UserRowViewModel
                {
                    FullName = u.FullName,
                    Email = u.Email ?? string.Empty,
                    Roles = string.Join(", ", roles),
                    FacilityName = u.Facility?.Name ?? "-",
                    IsActive = u.IsActive
                });
            }

            return View(rows);
        }
    }
}
