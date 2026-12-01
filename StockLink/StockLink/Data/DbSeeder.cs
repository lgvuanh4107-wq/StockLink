using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StockLink.Models;

namespace StockLink.Data
{
    public static class DbSeeder
    {
        public static async Task SeedAsync(IServiceProvider sp)
        {
            var db = sp.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();

            var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

            // ----- Roles -----
            foreach (var role in new[] { AppRoles.Admin, AppRoles.Manager, AppRoles.Staff })
            {
                if (!await roleManager.RoleExistsAsync(role))
                    await roleManager.CreateAsync(new IdentityRole(role));
            }

            // ----- Tài khoản mẫu -----
            await CreateUserAsync(userManager, "admin@stocklink.com", "Admin@123", "Nguyễn Quản Trị", AppRoles.Admin);
            await CreateUserAsync(userManager, "manager@stocklink.com", "Manager@123", "Trần Quản Lý", AppRoles.Manager);
            await CreateUserAsync(userManager, "staff@stocklink.com", "Staff@123", "Lê Nhân Viên", AppRoles.Staff);

            // ----- Dữ liệu mẫu -----
            if (await db.Warehouses.AnyAsync()) return;

            var electronics = new Category { Name = "Điện tử" };
            var food = new Category { Name = "Thực phẩm" };
            var home = new Category { Name = "Gia dụng" };
            var office = new Category { Name = "Văn phòng phẩm" };

            var p1 = new Product { Code = "SP001", Name = "Laptop Dell Inspiron 15", Unit = "Cái", Price = 15500000, Category = electronics };
            var p2 = new Product { Code = "SP002", Name = "Chuột không dây Logitech", Unit = "Cái", Price = 350000, Category = electronics };
            var p3 = new Product { Code = "SP003", Name = "Gạo ST25 (túi 5kg)", Unit = "Túi", Price = 185000, Category = food };
            var p4 = new Product { Code = "SP004", Name = "Mì gói Hảo Hảo (thùng 30 gói)", Unit = "Thùng", Price = 120000, Category = food };
            var p5 = new Product { Code = "SP005", Name = "Nồi cơm điện Sharp 1.8L", Unit = "Cái", Price = 1250000, Category = home };
            var p6 = new Product { Code = "SP006", Name = "Quạt đứng Senko", Unit = "Cái", Price = 780000, Category = home };
            var p7 = new Product { Code = "SP007", Name = "Giấy A4 Double A (ream)", Unit = "Ream", Price = 95000, Category = office };
            var p8 = new Product { Code = "SP008", Name = "Bút bi Thiên Long (hộp 20)", Unit = "Hộp", Price = 60000, Category = office };

            var hn = new Warehouse { Name = "Kho Hà Nội", Address = "Số 1 Phạm Văn Đồng, Cầu Giấy, Hà Nội", Phone = "0241234567" };
            var dn = new Warehouse { Name = "Kho Đà Nẵng", Address = "Số 25 Nguyễn Văn Linh, Hải Châu, Đà Nẵng", Phone = "0236123456" };
            var hcm = new Warehouse { Name = "Kho TP. Hồ Chí Minh", Address = "Số 99 Võ Văn Kiệt, Quận 1, TP.HCM", Phone = "0281234567" };

            db.Warehouses.AddRange(hn, dn, hcm);
            db.Products.AddRange(p1, p2, p3, p4, p5, p6, p7, p8);

            db.Inventories.AddRange(
                new InventoryItem { Warehouse = hn, Product = p1, Quantity = 40 },
                new InventoryItem { Warehouse = hn, Product = p2, Quantity = 120 },
                new InventoryItem { Warehouse = hn, Product = p3, Quantity = 15 },
                new InventoryItem { Warehouse = hn, Product = p7, Quantity = 300 },
                new InventoryItem { Warehouse = dn, Product = p3, Quantity = 200 },
                new InventoryItem { Warehouse = dn, Product = p4, Quantity = 8 },
                new InventoryItem { Warehouse = dn, Product = p5, Quantity = 60 },
                new InventoryItem { Warehouse = hcm, Product = p1, Quantity = 25 },
                new InventoryItem { Warehouse = hcm, Product = p6, Quantity = 12 },
                new InventoryItem { Warehouse = hcm, Product = p8, Quantity = 500 }
            );

            await db.SaveChangesAsync();
        }

        private static async Task CreateUserAsync(UserManager<ApplicationUser> userManager,
            string email, string password, string fullName, string role)
        {
            if (await userManager.FindByEmailAsync(email) != null) return;

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = fullName,
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(user, password);
            if (result.Succeeded)
                await userManager.AddToRoleAsync(user, role);
        }
    }
}