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

        // Master Data
        public DbSet<Facility> Facilities => Set<Facility>();
        public DbSet<TransitTime> TransitTimes => Set<TransitTime>();
        public DbSet<Category> Categories => Set<Category>();
        public DbSet<Supplier> Suppliers => Set<Supplier>();
        public DbSet<Product> Products => Set<Product>();
        public DbSet<FacilityProductSetting> FacilityProductSettings => Set<FacilityProductSetting>();

        // Batch & Lot-Based Inventory
        public DbSet<Batch> Batches => Set<Batch>();
        public DbSet<StockLot> StockLots => Set<StockLot>();

        // Operational Documents
        public DbSet<StockReceipt> StockReceipts => Set<StockReceipt>();
        public DbSet<StockReceiptItem> StockReceiptItems => Set<StockReceiptItem>();
        public DbSet<StockIssue> StockIssues => Set<StockIssue>();
        public DbSet<StockIssueItem> StockIssueItems => Set<StockIssueItem>();
        public DbSet<TransferOrder> TransferOrders => Set<TransferOrder>();
        public DbSet<TransferOrderItem> TransferOrderItems => Set<TransferOrderItem>();
        public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
        public DbSet<StocktakeItem> StocktakeItems => Set<StocktakeItem>();

        // Traceability & System
        public DbSet<StockMovement> StockMovements => Set<StockMovement>();
        public DbSet<DocumentStatusLog> DocumentStatusLogs => Set<DocumentStatusLog>();
        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
        public DbSet<AiQueryLog> AiQueryLogs => Set<AiQueryLog>();
        public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // ApplicationUser -> Facility
            builder.Entity<ApplicationUser>()
                .HasOne(u => u.Facility)
                .WithMany(f => f.Users)
                .HasForeignKey(u => u.FacilityId)
                .OnDelete(DeleteBehavior.Restrict);

            // Facility
            builder.Entity<Facility>()
                .HasIndex(f => f.Code)
                .IsUnique();

            // TransitTime
            builder.Entity<TransitTime>(e =>
            {
                e.HasIndex(t => new { t.FromFacilityId, t.ToFacilityId }).IsUnique();
                e.Property(t => t.TransitDays).HasPrecision(5, 2);

                e.HasOne(t => t.FromFacility)
                    .WithMany()
                    .HasForeignKey(t => t.FromFacilityId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.ToFacility)
                    .WithMany()
                    .HasForeignKey(t => t.ToFacilityId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // Supplier
            builder.Entity<Supplier>()
                .HasIndex(s => s.Code)
                .IsUnique();

            // Product
            builder.Entity<Product>(e =>
            {
                e.HasIndex(p => p.Code).IsUnique();
                e.Property(p => p.ReferenceCost).HasPrecision(18, 2);
            });

            // FacilityProductSetting
            builder.Entity<FacilityProductSetting>()
                .HasIndex(fps => new { fps.FacilityId, fps.ProductId })
                .IsUnique();

            // Batch
            builder.Entity<Batch>(e =>
            {
                e.HasIndex(b => new { b.ProductId, b.BatchNumber }).IsUnique();
                e.Property(b => b.UnitCost).HasPrecision(18, 2);
            });

            // StockLot
            builder.Entity<StockLot>(e =>
            {
                e.HasIndex(sl => new { sl.FacilityId, sl.BatchId }).IsUnique();
                e.Property(sl => sl.RowVersion).IsRowVersion();
            });

            // StockReceipt & StockReceiptItem
            builder.Entity<StockReceipt>(e =>
            {
                e.HasIndex(r => r.Code).IsUnique();

                e.HasOne(r => r.CreatedBy)
                    .WithMany()
                    .HasForeignKey(r => r.CreatedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(r => r.ApprovedBy)
                    .WithMany()
                    .HasForeignKey(r => r.ApprovedById)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<StockReceiptItem>()
                .Property(i => i.UnitCost)
                .HasPrecision(18, 2);

            // StockIssue & StockIssueItem
            builder.Entity<StockIssue>(e =>
            {
                e.HasIndex(i => i.Code).IsUnique();
                e.Property(i => i.TotalValue).HasPrecision(18, 2);

                e.HasOne(i => i.CreatedBy)
                    .WithMany()
                    .HasForeignKey(i => i.CreatedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(i => i.ApprovedBy)
                    .WithMany()
                    .HasForeignKey(i => i.ApprovedById)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<StockIssueItem>()
                .Property(i => i.UnitCost)
                .HasPrecision(18, 2);

            // TransferOrder & TransferOrderItem
            builder.Entity<TransferOrder>(e =>
            {
                e.HasIndex(t => t.Code).IsUnique();

                e.HasOne(t => t.FromFacility)
                    .WithMany()
                    .HasForeignKey(t => t.FromFacilityId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.ToFacility)
                    .WithMany()
                    .HasForeignKey(t => t.ToFacilityId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.CreatedBy)
                    .WithMany()
                    .HasForeignKey(t => t.CreatedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.ApprovedBy)
                    .WithMany()
                    .HasForeignKey(t => t.ApprovedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.ShippedBy)
                    .WithMany()
                    .HasForeignKey(t => t.ShippedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(t => t.ReceivedBy)
                    .WithMany()
                    .HasForeignKey(t => t.ReceivedById)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // Stocktake
            builder.Entity<Stocktake>(e =>
            {
                e.HasIndex(s => s.Code).IsUnique();

                e.HasOne(s => s.CreatedBy)
                    .WithMany()
                    .HasForeignKey(s => s.CreatedById)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(s => s.ApprovedBy)
                    .WithMany()
                    .HasForeignKey(s => s.ApprovedById)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // StockMovement
            builder.Entity<StockMovement>()
                .HasOne(m => m.CreatedBy)
                .WithMany()
                .HasForeignKey(m => m.CreatedById)
                .OnDelete(DeleteBehavior.Restrict);

            // DocumentStatusLog
            builder.Entity<DocumentStatusLog>()
                .HasOne(l => l.ChangedBy)
                .WithMany()
                .HasForeignKey(l => l.ChangedById)
                .OnDelete(DeleteBehavior.Restrict);

            // AuditLog
            builder.Entity<AuditLog>()
                .HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // AiQueryLog
            builder.Entity<AiQueryLog>()
                .HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // SystemSetting
            builder.Entity<SystemSetting>()
                .HasIndex(s => s.Key)
                .IsUnique();

            // Enforce DeleteBehavior.Restrict across all foreign keys to prevent accidental cascade deletes
            // and SQL Server multiple cascade path errors.
            foreach (var foreignKey in builder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }
}
