using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StockLink.Models;

namespace StockLink.Data
{
    public static class DbSeeder
    {
        public static async Task SeedAsync(IServiceProvider serviceProvider)
        {
            var db = serviceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();

            var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // Ensure all 5 system roles exist
            foreach (var role in AppRoles.All)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }

            // Ensure default SystemAdmin account exists
            const string adminEmail = "admin@stocklink.com";
            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            if (adminUser == null)
            {
                adminUser = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    FullName = "System Administrator",
                    EmailConfirmed = true,
                    IsActive = true
                };

                var result = await userManager.CreateAsync(adminUser, "Admin@123");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(adminUser, AppRoles.SystemAdmin);
                }
            }
            else if (!await userManager.IsInRoleAsync(adminUser, AppRoles.SystemAdmin))
            {
                await userManager.AddToRoleAsync(adminUser, AppRoles.SystemAdmin);
            }
        }
    }
}
