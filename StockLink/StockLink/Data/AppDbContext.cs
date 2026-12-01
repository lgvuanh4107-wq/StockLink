using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StockLink.Models;

namespace StockLink.Data
{
    public class AppDbContext : IdentityDbContext<ApplicationUser>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Warehouse> Warehouses { get; set; }
        public DbSet<Category> Categories { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<InventoryItem> Inventories { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Product>().Property(p => p.Price).HasPrecision(18, 2);
            builder.Entity<Product>().HasIndex(p => p.Code).IsUnique();

            // Mỗi sản phẩm chỉ có 1 dòng tồn kho trong 1 kho
            builder.Entity<InventoryItem>()
                .HasIndex(i => new { i.WarehouseId, i.ProductId }).IsUnique();
        }
    }
}