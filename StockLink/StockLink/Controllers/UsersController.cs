using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using StockLink.Models;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize(Roles = AppRoles.Admin)]
    public class UsersController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public UsersController(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task<IActionResult> Index()
        {
            var rows = new List<UserRowViewModel>();
            foreach (var u in _userManager.Users.OrderBy(u => u.Email).ToList())
            {
                var roles = await _userManager.GetRolesAsync(u);
                rows.Add(new UserRowViewModel
                {
                    FullName = u.FullName,
                    Email = u.Email ?? "",
                    Roles = string.Join(", ", roles)
                });
            }
            return View(rows);
        }
    }
}