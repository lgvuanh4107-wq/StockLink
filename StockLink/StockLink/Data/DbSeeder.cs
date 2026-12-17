using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.Data
{
    public static class DbSeeder
    {
        private const string DemoPassword = "StockLink@123";

        public static async Task SeedAsync(IServiceProvider serviceProvider)
        {
            var db = serviceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();

            var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // 0. Ensure all 5 system roles exist
            foreach (var role in AppRoles.All)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }

            // A. SystemSettings
            await SeedSystemSettingsAsync(db);

            // B. Facilities & TransitTimes
            await SeedFacilitiesAndTransitTimesAsync(db);

            // C. Categories, Suppliers & 20 Food Products
            await SeedCatalogMasterDataAsync(db);

            // D. Demo User Accounts (9 accounts across all 5 roles)
            await SeedDemoUsersAsync(db, userManager);

            // E. Batches, StockLots & 14-Day Sales History (Task B4.2)
            await SeedInventoryAndSalesHistoryAsync(db, userManager);
        }

        private static async Task SeedSystemSettingsAsync(AppDbContext db)
        {
            if (await db.SystemSettings.AnyAsync())
            {
                return;
            }

            db.SystemSettings.AddRange(
                new SystemSetting
                {
                    Key = "SafetyStockDays",
                    Value = "2",
                    Description = "Safety stock coverage in days"
                },
                new SystemSetting
                {
                    Key = "ReplenishmentCycleDays",
                    Value = "3",
                    Description = "Standard replenishment cycle in days"
                },
                new SystemSetting
                {
                    Key = "SameProvinceTransitDays",
                    Value = "0.5",
                    Description = "Default transit days within the same province"
                },
                new SystemSetting
                {
                    Key = "SameRegionTransitDays",
                    Value = "1.0",
                    Description = "Default transit days within the same region"
                },
                new SystemSetting
                {
                    Key = "CrossRegionTransitDays",
                    Value = "2.0",
                    Description = "Default transit days across different regions"
                },
                new SystemSetting
                {
                    Key = "NearExpiryDefaultPercent",
                    Value = "25",
                    Description = "Default near-expiry alert window as % of shelf life"
                },
                new SystemSetting
                {
                    Key = "MinReceiptShelfLifeRatio",
                    Value = "0.6667",
                    Description = "Minimum remaining shelf life ratio for normal supplier receipt"
                },
                new SystemSetting
                {
                    Key = "ExceptionReceiptShelfLifeRatio",
                    Value = "0.3333",
                    Description = "Minimum remaining shelf life ratio for manager-approved exception receipt"
                },
                new SystemSetting
                {
                    Key = "DisposalApprovalThreshold",
                    Value = "5000000",
                    Description = "VND value above which disposal requires Supply Chain Manager approval"
                },
                new SystemSetting
                {
                    Key = "StocktakeVarianceValueThreshold",
                    Value = "2000000",
                    Description = "VND variance above which stocktake adjustment requires Supply Chain Manager approval"
                },
                new SystemSetting
                {
                    Key = "StocktakeVariancePercentThreshold",
                    Value = "5",
                    Description = "Percentage variance above which stocktake adjustment requires Supply Chain Manager approval"
                }
            );

            await db.SaveChangesAsync();
        }

        private static async Task SeedFacilitiesAndTransitTimesAsync(AppDbContext db)
        {
            if (await db.Facilities.AnyAsync())
            {
                return;
            }

            var dcNorth = new Facility
            {
                Code = "DC-NORTH",
                Name = "Northern Distribution Center",
                Type = FacilityType.DistributionCenter,
                Province = "Bac Ninh",
                Region = Region.North,
                Address = "VSIP Industrial Park, Tu Son, Bac Ninh",
                HasChilledStorage = true,
                HasFrozenStorage = true,
                IsActive = true
            };

            var smTn = new Facility
            {
                Code = "SM-TN01",
                Name = "GreenMart Thai Nguyen",
                Type = FacilityType.Supermarket,
                Province = "Thai Nguyen",
                Region = Region.North,
                Address = "286 Luong Ngoc Quyen, Thai Nguyen City, Thai Nguyen",
                HasChilledStorage = true,
                HasFrozenStorage = true,
                IsActive = true
            };

            var smHn = new Facility
            {
                Code = "SM-HN01",
                Name = "GreenMart Hanoi Cau Giay",
                Type = FacilityType.Supermarket,
                Province = "Hanoi",
                Region = Region.North,
                Address = "122 Xuan Thuy, Cau Giay, Hanoi",
                HasChilledStorage = true,
                HasFrozenStorage = true,
                IsActive = true
            };

            db.Facilities.AddRange(dcNorth, smTn, smHn);
            await db.SaveChangesAsync();

            if (!await db.TransitTimes.AnyAsync())
            {
                var pairs = new (Facility A, Facility B, decimal Days)[]
                {
                    (dcNorth, smTn, 0.5m),
                    (dcNorth, smHn, 0.5m),
                    (smHn, smTn, 0.5m)
                };

                foreach (var (a, b, days) in pairs)
                {
                    db.TransitTimes.Add(new TransitTime
                    {
                        FromFacilityId = a.Id,
                        ToFacilityId = b.Id,
                        TransitDays = days
                    });
                    db.TransitTimes.Add(new TransitTime
                    {
                        FromFacilityId = b.Id,
                        ToFacilityId = a.Id,
                        TransitDays = days
                    });
                }

                await db.SaveChangesAsync();
            }
        }

        private static async Task SeedCatalogMasterDataAsync(AppDbContext db)
        {
            if (await db.Categories.AnyAsync())
            {
                return;
            }

            // 7 Categories
            var catNoodles = new Category
            {
                Name = "Instant Noodles & Dry Food",
                Description = "Packaged instant noodles, pho, and shelf-stable dry goods"
            };
            var catRice = new Category
            {
                Name = "Rice & Grains",
                Description = "Packaged fragrant rice, white rice, and staple grains"
            };
            var catCondiments = new Category
            {
                Name = "Cooking Oil & Condiments",
                Description = "Cooking oils, fish sauce, chili sauce, and seasonings"
            };
            var catDairy = new Category
            {
                Name = "Dairy & Chilled",
                Description = "Fresh milk, UHT milk, yogurt, and chilled dairy products"
            };
            var catBeverages = new Category
            {
                Name = "Beverages",
                Description = "Bottled water, soft drinks, and ready-to-drink beverages"
            };
            var catFrozen = new Category
            {
                Name = "Frozen Meat & Seafood",
                Description = "Frozen pork, poultry, and fish fillets requiring frozen storage"
            };
            var catProduce = new Category
            {
                Name = "Fresh Produce & Eggs",
                Description = "Fresh eggs, vegetables, and fruits"
            };

            db.Categories.AddRange(catNoodles, catRice, catCondiments, catDairy, catBeverages, catFrozen, catProduce);

            // 4 Suppliers
            if (!await db.Suppliers.AnyAsync())
            {
                db.Suppliers.AddRange(
                    new Supplier
                    {
                        Code = "SUP-01",
                        Name = "Acecook Vietnam JSC",
                        ContactName = "Tran Quoc Bao",
                        Phone = "028-3815-4064",
                        Email = "sales@acecookvietnam.vn",
                        Address = "Tan Binh Industrial Park, Ho Chi Minh City",
                        IsActive = true
                    },
                    new Supplier
                    {
                        Code = "SUP-02",
                        Name = "Vinamilk Dairy JSC",
                        ContactName = "Nguyen Thi Lan",
                        Phone = "028-5415-5555",
                        Email = "supply@vinamilk.com.vn",
                        Address = "10 Tan Trao, District 7, Ho Chi Minh City",
                        IsActive = true
                    },
                    new Supplier
                    {
                        Code = "SUP-03",
                        Name = "Wilmar CLV Oil & Rice",
                        ContactName = "Le Minh Tuan",
                        Phone = "028-3823-9999",
                        Email = "orders@wilmarclv.com",
                        Address = "Hiep Phuoc Industrial Park, Ho Chi Minh City",
                        IsActive = true
                    },
                    new Supplier
                    {
                        Code = "SUP-04",
                        Name = "CP Foods Vietnam",
                        ContactName = "Pham Hoang Long",
                        Phone = "0251-3836-251",
                        Email = "b2b@cp.com.vn",
                        Address = "Bien Hoa 2 Industrial Zone, Dong Nai",
                        IsActive = true
                    }
                );
            }

            // 20 English Food Products across all 7 categories and 3 storage types
            if (!await db.Products.AnyAsync())
            {
                db.Products.AddRange(
                    // 1. Instant Noodles & Dry Food
                    new Product
                    {
                        Code = "NDL-001",
                        Barcode = "8934563138165",
                        Name = "Hao Hao Instant Noodles (Box of 30)",
                        Category = catNoodles,
                        Unit = "Box",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 180,
                        ExpiryWarningDays = 45,
                        ReferenceCost = 115000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "NDL-002",
                        Barcode = "8934563201128",
                        Name = "Omachi Spicy Noodles (Box of 30)",
                        Category = catNoodles,
                        Unit = "Box",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 180,
                        ExpiryWarningDays = 45,
                        ReferenceCost = 225000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "NDL-003",
                        Barcode = "8934561001249",
                        Name = "Vifon Pho Bo (Box of 24)",
                        Category = catNoodles,
                        Unit = "Box",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 240,
                        ExpiryWarningDays = 60,
                        ReferenceCost = 185000m,
                        IsActive = true
                    },

                    // 2. Rice & Grains
                    new Product
                    {
                        Code = "RIC-001",
                        Barcode = "8936012340012",
                        Name = "ST25 Fragrant Rice (5kg Bag)",
                        Category = catRice,
                        Unit = "Bag",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 360,
                        ExpiryWarningDays = 90,
                        ReferenceCost = 175000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "RIC-002",
                        Barcode = "8936012340029",
                        Name = "Jasmine White Rice (10kg Bag)",
                        Category = catRice,
                        Unit = "Bag",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 360,
                        ExpiryWarningDays = 90,
                        ReferenceCost = 210000m,
                        IsActive = true
                    },

                    // 3. Cooking Oil & Condiments
                    new Product
                    {
                        Code = "CND-001",
                        Barcode = "8934712102023",
                        Name = "Neptune Cooking Oil (2L Bottle)",
                        Category = catCondiments,
                        Unit = "Bottle",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 540,
                        ExpiryWarningDays = 135,
                        ReferenceCost = 98000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "CND-002",
                        Barcode = "8936017361015",
                        Name = "Nam Ngu Fish Sauce (750ml Bottle)",
                        Category = catCondiments,
                        Unit = "Bottle",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 360,
                        ExpiryWarningDays = 90,
                        ReferenceCost = 48000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "CND-003",
                        Barcode = "8936017362050",
                        Name = "Chinsu Chili Sauce (500g Bottle)",
                        Category = catCondiments,
                        Unit = "Bottle",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 270,
                        ExpiryWarningDays = 68,
                        ReferenceCost = 26000m,
                        IsActive = true
                    },

                    // 4. Dairy & Chilled
                    new Product
                    {
                        Code = "DRY-001",
                        Barcode = "8934673100120",
                        Name = "Vinamilk Fresh Milk 100% (Pack of 4)",
                        Category = catDairy,
                        Unit = "Pack",
                        StorageType = StorageType.Chilled,
                        StandardShelfLifeDays = 20,
                        ExpiryWarningDays = 5,
                        ReferenceCost = 32000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "DRY-002",
                        Barcode = "8934673200455",
                        Name = "Vinamilk Aloe Vera Yogurt (Pack of 4)",
                        Category = catDairy,
                        Unit = "Pack",
                        StorageType = StorageType.Chilled,
                        StandardShelfLifeDays = 45,
                        ExpiryWarningDays = 11,
                        ReferenceCost = 28000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "DRY-003",
                        Barcode = "8935217400489",
                        Name = "TH True Milk Low Sugar (Carton of 48)",
                        Category = catDairy,
                        Unit = "Carton",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 180,
                        ExpiryWarningDays = 45,
                        ReferenceCost = 365000m,
                        IsActive = true
                    },

                    // 5. Beverages
                    new Product
                    {
                        Code = "BEV-001",
                        Barcode = "8935001700245",
                        Name = "Lavie Mineral Water (Case of 24)",
                        Category = catBeverages,
                        Unit = "Case",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 365,
                        ExpiryWarningDays = 90,
                        ReferenceCost = 86000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "BEV-002",
                        Barcode = "8935049500241",
                        Name = "Coca-Cola Sleek Can (Case of 24)",
                        Category = catBeverages,
                        Unit = "Case",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 365,
                        ExpiryWarningDays = 90,
                        ReferenceCost = 195000m,
                        IsActive = true
                    },

                    // 6. Frozen Meat & Seafood
                    new Product
                    {
                        Code = "FRZ-001",
                        Barcode = "8935088101010",
                        Name = "CP Frozen Pork Belly (1kg Pack)",
                        Category = catFrozen,
                        Unit = "Pack",
                        StorageType = StorageType.Frozen,
                        StandardShelfLifeDays = 180,
                        ExpiryWarningDays = 45,
                        ReferenceCost = 145000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "FRZ-002",
                        Barcode = "8935088102024",
                        Name = "CP Frozen Chicken Breast (1kg Pack)",
                        Category = catFrozen,
                        Unit = "Pack",
                        StorageType = StorageType.Frozen,
                        StandardShelfLifeDays = 180,
                        ExpiryWarningDays = 45,
                        ReferenceCost = 89000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "FRZ-003",
                        Barcode = "8935088203011",
                        Name = "Frozen Basa Fish Fillet (1kg Pack)",
                        Category = catFrozen,
                        Unit = "Pack",
                        StorageType = StorageType.Frozen,
                        StandardShelfLifeDays = 240,
                        ExpiryWarningDays = 60,
                        ReferenceCost = 76000m,
                        IsActive = true
                    },

                    // 7. Fresh Produce & Eggs
                    new Product
                    {
                        Code = "FRS-001",
                        Barcode = "8935088300109",
                        Name = "CP Fresh Chicken Eggs (Tray of 10)",
                        Category = catProduce,
                        Unit = "Tray",
                        StorageType = StorageType.Chilled,
                        StandardShelfLifeDays = 21,
                        ExpiryWarningDays = 5,
                        ReferenceCost = 31000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "FRS-002",
                        Barcode = "8936099100501",
                        Name = "Da Lat Hydroponic Lettuce (500g Pack)",
                        Category = catProduce,
                        Unit = "Pack",
                        StorageType = StorageType.Chilled,
                        StandardShelfLifeDays = 8,
                        ExpiryWarningDays = 2,
                        ReferenceCost = 24000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "FRS-003",
                        Barcode = "8936099100518",
                        Name = "Cherry Tomatoes (500g Box)",
                        Category = catProduce,
                        Unit = "Box",
                        StorageType = StorageType.Chilled,
                        StandardShelfLifeDays = 12,
                        ExpiryWarningDays = 3,
                        ReferenceCost = 29000m,
                        IsActive = true
                    },
                    new Product
                    {
                        Code = "FRS-004",
                        Barcode = "8936099101003",
                        Name = "Cavendish Bananas (1kg Bunch)",
                        Category = catProduce,
                        Unit = "Bunch",
                        StorageType = StorageType.Ambient,
                        StandardShelfLifeDays = 8,
                        ExpiryWarningDays = 2,
                        ReferenceCost = 27000m,
                        IsActive = true
                    }
                );
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedDemoUsersAsync(AppDbContext db, UserManager<ApplicationUser> userManager)
        {
            var facilitiesByCode = await db.Facilities
                .AsNoTracking()
                .ToDictionaryAsync(f => f.Code, f => f.Id);

            int? GetFacilityId(string? code) =>
                code != null && facilitiesByCode.TryGetValue(code, out var id) ? id : null;

            var demoUsers = new (string Email, string FullName, string Role, string? FacilityCode)[]
            {
                ("admin@stocklink.com", "System Administrator", AppRoles.SystemAdmin, null),
                ("chain@stocklink.com", "Nguyen Minh Quan", AppRoles.SupplyChainManager, null),
                ("mgr.dcnorth@stocklink.com", "Tran Van Hung", AppRoles.FacilityManager, "DC-NORTH"),
                ("staff.dcnorth@stocklink.com", "Le Thi Mai", AppRoles.WarehouseStaff, "DC-NORTH"),
                ("mgr.tn@stocklink.com", "Pham Thu Ha", AppRoles.FacilityManager, "SM-TN01"),
                ("staff.tn@stocklink.com", "Hoang Van Nam", AppRoles.WarehouseStaff, "SM-TN01"),
                ("mgr.hn@stocklink.com", "Vu Duc Anh", AppRoles.FacilityManager, "SM-HN01"),
                ("staff.hn@stocklink.com", "Do Thanh Tung", AppRoles.WarehouseStaff, "SM-HN01"),
                ("accountant@stocklink.com", "Bui Lan Huong", AppRoles.Accountant, null)
            };

            foreach (var (email, fullName, role, facilityCode) in demoUsers)
            {
                var targetFacilityId = GetFacilityId(facilityCode);
                var user = await userManager.FindByEmailAsync(email);

                if (user == null)
                {
                    user = new ApplicationUser
                    {
                        UserName = email,
                        Email = email,
                        FullName = fullName,
                        FacilityId = targetFacilityId,
                        EmailConfirmed = true,
                        IsActive = true
                    };

                    var createResult = await userManager.CreateAsync(user, DemoPassword);
                    if (createResult.Succeeded)
                    {
                        await userManager.AddToRoleAsync(user, role);
                    }
                }
                else
                {
                    var needsUpdate = false;
                    if (user.FullName != fullName)
                    {
                        user.FullName = fullName;
                        needsUpdate = true;
                    }
                    if (user.FacilityId != targetFacilityId)
                    {
                        user.FacilityId = targetFacilityId;
                        needsUpdate = true;
                    }
                    if (!user.EmailConfirmed)
                    {
                        user.EmailConfirmed = true;
                        needsUpdate = true;
                    }
                    if (!user.IsActive)
                    {
                        user.IsActive = true;
                        needsUpdate = true;
                    }

                    if (needsUpdate)
                    {
                        await userManager.UpdateAsync(user);
                    }

                    if (!await userManager.CheckPasswordAsync(user, DemoPassword))
                    {
                        var token = await userManager.GeneratePasswordResetTokenAsync(user);
                        await userManager.ResetPasswordAsync(user, token, DemoPassword);
                    }

                    var currentRoles = await userManager.GetRolesAsync(user);
                    if (!currentRoles.Contains(role))
                    {
                        if (currentRoles.Any())
                        {
                            await userManager.RemoveFromRolesAsync(user, currentRoles);
                        }
                        await userManager.AddToRoleAsync(user, role);
                    }
                }
            }
        }

        private static async Task SeedInventoryAndSalesHistoryAsync(AppDbContext db, UserManager<ApplicationUser> userManager)
        {
            if (await db.Batches.AnyAsync())
            {
                return;
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var rng = new Random(2026);

            var products = await db.Products.AsNoTracking().ToListAsync();
            var productsByCode = products.ToDictionary(p => p.Code, p => p);
            var suppliersByCode = await db.Suppliers.AsNoTracking().ToDictionaryAsync(s => s.Code, s => s.Id);
            var facilities = await db.Facilities.AsNoTracking().ToListAsync();
            var facilitiesByCode = facilities.ToDictionary(f => f.Code, f => f);

            int? ResolveSupplierId(string productCode)
            {
                var supCode = productCode switch
                {
                    var c when c.StartsWith("NDL-") => "SUP-01",
                    var c when c.StartsWith("DRY-") || c.StartsWith("BEV-") => "SUP-02",
                    var c when c.StartsWith("RIC-") || c.StartsWith("CND-") => "SUP-03",
                    _ => "SUP-04"
                };
                return suppliersByCode.TryGetValue(supCode, out var id) ? id : null;
            }

            // ----- A. Seed Batches -----
            var batches = new List<Batch>();
            var primaryBatchByProductCode = new Dictionary<string, Batch>();

            // NDL-001: 3 distinct batches for FEFO demonstration
            var ndl001 = productsByCode["NDL-001"];
            var ndlBatchOld = new Batch
            {
                ProductId = ndl001.Id,
                BatchNumber = "LOT-NDL-2601",
                ManufactureDate = today.AddDays(-95),
                ExpiryDate = today.AddDays(85),
                SupplierId = ResolveSupplierId(ndl001.Code),
                UnitCost = ndl001.ReferenceCost,
                CreatedAt = DateTime.UtcNow.AddDays(-30)
            };
            var ndlBatchNew = new Batch
            {
                ProductId = ndl001.Id,
                BatchNumber = "LOT-NDL-2602",
                ManufactureDate = today.AddDays(-25),
                ExpiryDate = today.AddDays(155),
                SupplierId = ResolveSupplierId(ndl001.Code),
                UnitCost = ndl001.ReferenceCost,
                CreatedAt = DateTime.UtcNow.AddDays(-15)
            };
            var ndlBatchNear = new Batch
            {
                ProductId = ndl001.Id,
                BatchNumber = "LOT-NDL-NEAR",
                ManufactureDate = today.AddDays(-155),
                ExpiryDate = today.AddDays(25),
                SupplierId = ResolveSupplierId(ndl001.Code),
                UnitCost = ndl001.ReferenceCost,
                CreatedAt = DateTime.UtcNow.AddDays(-40)
            };
            batches.AddRange(new[] { ndlBatchOld, ndlBatchNew, ndlBatchNear });
            primaryBatchByProductCode["NDL-001"] = ndlBatchNew;

            // Remaining 19 products: 1 healthy batch per product
            foreach (var product in products.Where(p => p.Code != "NDL-001").OrderBy(p => p.Code))
            {
                var ageDays = Math.Max(1, product.StandardShelfLifeDays / 6);
                var mfg = today.AddDays(-ageDays);
                var exp = mfg.AddDays(product.StandardShelfLifeDays);

                var healthyBatch = new Batch
                {
                    ProductId = product.Id,
                    BatchNumber = $"LOT-{product.Code.Replace("-", "")}-A",
                    ManufactureDate = mfg,
                    ExpiryDate = exp,
                    SupplierId = ResolveSupplierId(product.Code),
                    UnitCost = product.ReferenceCost,
                    CreatedAt = DateTime.UtcNow.AddDays(-20)
                };
                batches.Add(healthyBatch);
                primaryBatchByProductCode[product.Code] = healthyBatch;
            }

            // 4 Near-expiry batches (ExpiryDate between today+2 and today+15)
            Batch CreateSpecialBatch(string productCode, string batchNumber, int daysUntilExpiry)
            {
                var p = productsByCode[productCode];
                var exp = today.AddDays(daysUntilExpiry);
                var mfg = exp.AddDays(-p.StandardShelfLifeDays);
                return new Batch
                {
                    ProductId = p.Id,
                    BatchNumber = batchNumber,
                    ManufactureDate = mfg,
                    ExpiryDate = exp,
                    SupplierId = ResolveSupplierId(p.Code),
                    UnitCost = p.ReferenceCost,
                    CreatedAt = DateTime.UtcNow.AddDays(-25)
                };
            }

            var batchDry001Near = CreateSpecialBatch("DRY-001", "LOT-DRY001-NEAR", 3);
            var batchDry002Near = CreateSpecialBatch("DRY-002", "LOT-DRY002-NEAR", 7);
            var batchBev002Near = CreateSpecialBatch("BEV-002", "LOT-BEV002-NEAR", 14);
            var batchFrs001Near = CreateSpecialBatch("FRS-001", "LOT-FRS001-NEAR", 4);

            // 3 Already-expired batches (ExpiryDate = today-3 and today-5)
            var batchDry001Exp = CreateSpecialBatch("DRY-001", "LOT-DRY001-EXP", -3);
            var batchDry002Exp = CreateSpecialBatch("DRY-002", "LOT-DRY002-EXP", -5);
            var batchFrs002Exp = CreateSpecialBatch("FRS-002", "LOT-FRS002-EXP", -3);

            batches.AddRange(new[]
            {
                batchDry001Near, batchDry002Near, batchBev002Near, batchFrs001Near,
                batchDry001Exp, batchDry002Exp, batchFrs002Exp
            });

            db.Batches.AddRange(batches);
            await db.SaveChangesAsync();

            // ----- B. Seed StockLots Across All 3 Northern Facilities -----
            var stockLots = new List<StockLot>();
            var lotKeys = new HashSet<(int FacilityId, int BatchId)>();

            void AddLot(Facility facility, Batch batch, int qtyOnHand)
            {
                if (!lotKeys.Add((facility.Id, batch.Id)))
                {
                    return;
                }

                stockLots.Add(new StockLot
                {
                    FacilityId = facility.Id,
                    BatchId = batch.Id,
                    QuantityOnHand = qtyOnHand,
                    QuantityReserved = 0
                });
            }

            // Primary Demo Scenario: NDL-001 across Northern facilities (DC-NORTH, SM-HN01, SM-TN01)
            AddLot(facilitiesByCode["SM-TN01"], ndlBatchOld, 8);        // Critical shortage at Thai Nguyen (8 boxes total)
            AddLot(facilitiesByCode["DC-NORTH"], ndlBatchOld, 250);     // Surplus DC-NORTH (650 total across 2 batches)
            AddLot(facilitiesByCode["DC-NORTH"], ndlBatchNew, 400);
            AddLot(facilitiesByCode["SM-HN01"], ndlBatchNew, 280);      // Surplus SM-HN01 (320 total)
            AddLot(facilitiesByCode["SM-HN01"], ndlBatchNear, 40);

            // Intentional low-stock / out-of-stock overrides at Northern supermarkets (HN & TN)
            var lowOrZeroOverrides = new Dictionary<(string FacilityCode, string ProductCode), int>
            {
                [("SM-TN01", "BEV-001")] = 5,
                [("SM-TN01", "RIC-001")] = 6,
                [("SM-TN01", "FRS-003")] = 0,
                [("SM-HN01", "CND-001")] = 14,
                [("SM-HN01", "FRS-002")] = 4,
                [("SM-HN01", "CND-003")] = 0
            };

            // Other 19 products across all 3 Northern facilities (respecting storage compatibility)
            foreach (var facility in facilities.OrderBy(f => f.Code))
            {
                foreach (var product in products.Where(p => p.Code != "NDL-001").OrderBy(p => p.Code))
                {
                    if (product.StorageType == StorageType.Frozen && !facility.HasFrozenStorage)
                    {
                        continue;
                    }
                    if (product.StorageType == StorageType.Chilled && !facility.HasChilledStorage)
                    {
                        continue;
                    }

                    int qty;
                    if (lowOrZeroOverrides.TryGetValue((facility.Code, product.Code), out var overrideQty))
                    {
                        qty = overrideQty;
                    }
                    else if (facility.Type == FacilityType.DistributionCenter)
                    {
                        qty = rng.Next(180, 421);
                    }
                    else
                    {
                        qty = rng.Next(30, 111);
                    }

                    AddLot(facility, primaryBatchByProductCode[product.Code], qty);
                }
            }

            // Place near-expiry & already-expired batches (12 to 25 units) at DC-NORTH, SM-TN01, and SM-HN01
            AddLot(facilitiesByCode["DC-NORTH"], batchDry002Near, 24);
            AddLot(facilitiesByCode["DC-NORTH"], batchBev002Near, 22);
            AddLot(facilitiesByCode["DC-NORTH"], batchDry001Exp, 15);

            AddLot(facilitiesByCode["SM-TN01"], batchDry001Near, 18);
            AddLot(facilitiesByCode["SM-TN01"], batchFrs001Near, 14);
            AddLot(facilitiesByCode["SM-TN01"], batchFrs002Exp, 12);

            AddLot(facilitiesByCode["SM-HN01"], batchDry002Near, 16);
            AddLot(facilitiesByCode["SM-HN01"], batchDry002Exp, 14);

            db.StockLots.AddRange(stockLots);
            await db.SaveChangesAsync();

            // ----- C. Seed 14-Day Sales History (StockIssue DailySale + StockIssueItem + StockMovement) -----
            var staffUsers = await userManager.GetUsersInRoleAsync(AppRoles.WarehouseStaff);
            var staffByFacilityId = staffUsers
                .Where(u => u.FacilityId.HasValue)
                .GroupBy(u => u.FacilityId!.Value)
                .ToDictionary(g => g.Key, g => g.First().Id);

            var chainManager = await userManager.FindByEmailAsync("chain@stocklink.com");
            var fallbackUserId = chainManager?.Id
                ?? (await db.Users.AsNoTracking().Select(u => u.Id).FirstAsync());

            var supermarkets = facilities
                .Where(f => f.Type == FacilityType.Supermarket)
                .OrderBy(f => f.Code)
                .ToList();

            var topProductCodes = new[] { "NDL-001", "RIC-001", "CND-001", "DRY-001", "BEV-001", "FRS-001", "FRZ-001" };
            var tnNoodleBaseline = new[] { 12, 11, 13, 12, 14, 11, 12, 13, 12, 11, 13 }; // Days -14 to -4

            var stockLotQtyByKey = stockLots.ToDictionary(l => (l.FacilityId, l.BatchId), l => l.QuantityOnHand);
            var salesIssues = new List<StockIssue>();

            foreach (var sm in supermarkets)
            {
                var createdById = staffByFacilityId.TryGetValue(sm.Id, out var staffId) ? staffId : fallbackUserId;

                for (var dayOffset = -14; dayOffset <= -1; dayOffset++)
                {
                    var saleDate = today.AddDays(dayOffset);
                    var saleTimestampUtc = DateTime.SpecifyKind(
                        saleDate.ToDateTime(new TimeOnly(18, 0)), DateTimeKind.Utc).AddHours(-7);

                    var issue = new StockIssue
                    {
                        Code = $"SALE-{sm.Code}-{saleDate:yyyyMMdd}",
                        FacilityId = sm.Id,
                        IssueType = IssueType.DailySale,
                        Status = DocumentStatus.Completed,
                        Reason = "Daily POS sales summary",
                        CreatedById = createdById,
                        CreatedAt = saleTimestampUtc,
                        ApprovedById = createdById,
                        ApprovedAt = saleTimestampUtc
                    };

                    foreach (var prodCode in topProductCodes)
                    {
                        var product = productsByCode[prodCode];
                        if (product.StorageType == StorageType.Frozen && !sm.HasFrozenStorage)
                        {
                            continue;
                        }

                        var batch = (sm.Code == "SM-TN01" && prodCode == "NDL-001")
                            ? ndlBatchOld
                            : primaryBatchByProductCode[prodCode];

                        int qty;
                        if (sm.Code == "SM-TN01" && prodCode == "NDL-001")
                        {
                            qty = dayOffset switch
                            {
                                -3 => 45,
                                -2 => 55,
                                -1 => 60,
                                _ => tnNoodleBaseline[dayOffset + 14]
                            };
                        }
                        else
                        {
                            qty = rng.Next(4, 19);
                        }

                        issue.Items.Add(new StockIssueItem
                        {
                            ProductId = product.Id,
                            BatchId = batch.Id,
                            Quantity = qty,
                            UnitCost = batch.UnitCost,
                            Note = "POS daily sale"
                        });
                    }

                    issue.TotalValue = issue.Items.Sum(i => i.Quantity * i.UnitCost);
                    salesIssues.Add(issue);
                }
            }

            db.StockIssues.AddRange(salesIssues);
            await db.SaveChangesAsync();

            // Build chronologically consistent StockMovement records ending at current StockLot.QuantityOnHand
            var totalSoldByKey = salesIssues
                .SelectMany(i => i.Items.Select(item => new { i.FacilityId, item.BatchId, item.Quantity }))
                .GroupBy(x => (x.FacilityId, x.BatchId))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

            var runningQtyByKey = new Dictionary<(int FacilityId, int BatchId), int>();
            foreach (var (key, totalSold) in totalSoldByKey)
            {
                var currentQty = stockLotQtyByKey.TryGetValue(key, out var onHand) ? onHand : 0;
                runningQtyByKey[key] = currentQty + totalSold;
            }

            var movements = new List<StockMovement>();
            foreach (var issue in salesIssues.OrderBy(i => i.CreatedAt).ThenBy(i => i.Id))
            {
                foreach (var item in issue.Items)
                {
                    var key = (issue.FacilityId, item.BatchId);
                    var qtyBefore = runningQtyByKey[key];
                    var qtyAfter = qtyBefore - item.Quantity;
                    runningQtyByKey[key] = qtyAfter;

                    movements.Add(new StockMovement
                    {
                        FacilityId = issue.FacilityId,
                        ProductId = item.ProductId,
                        BatchId = item.BatchId,
                        MovementType = MovementType.Sale,
                        QuantityChange = -item.Quantity,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = qtyAfter,
                        DocumentType = nameof(StockIssue),
                        DocumentId = issue.Id,
                        DocumentCode = issue.Code,
                        CreatedById = issue.CreatedById,
                        CreatedAt = issue.CreatedAt,
                        Note = "Historical daily sale"
                    });
                }
            }

            db.StockMovements.AddRange(movements);
            await db.SaveChangesAsync();

            // ----- D. Seed Northern Inter-Facility Transfers (DC-NORTH -> SM-HN01 & SM-TN01) -----
            if (!await db.TransferOrders.AnyAsync())
            {
                var dcNorthFac = facilitiesByCode["DC-NORTH"];
                var smHnFac = facilitiesByCode["SM-HN01"];
                var smTnFac = facilitiesByCode["SM-TN01"];

                var mgrHnId = (await userManager.FindByEmailAsync("mgr.hn@stocklink.com"))?.Id ?? fallbackUserId;
                var mgrTnId = (await userManager.FindByEmailAsync("mgr.tn@stocklink.com"))?.Id ?? fallbackUserId;
                var staffDcId = (await userManager.FindByEmailAsync("staff.dcnorth@stocklink.com"))?.Id ?? fallbackUserId;

                var ricProduct = productsByCode["RIC-001"];
                var ricBatch = primaryBatchByProductCode["RIC-001"];
                var bevProduct = productsByCode["BEV-001"];

                var trfInTransitCreated = DateTime.UtcNow.AddHours(-18);
                var trfInTransitApproved = DateTime.UtcNow.AddHours(-16);
                var trfInTransitShipped = DateTime.UtcNow.AddHours(-5);

                // 1. In-Transit transfer (DC-NORTH -> SM-HN01) ready for receiving & QR scan testing
                var trfInTransit = new TransferOrder
                {
                    Code = $"TRF-{today.AddDays(-1):yyyyMMdd}-0001",
                    FromFacilityId = dcNorthFac.Id,
                    ToFacilityId = smHnFac.Id,
                    IsUrgent = false,
                    Reason = "Scheduled Northern DC replenishment for GreenMart Hanoi",
                    CarrierName = "GreenMart Northern Fleet",
                    VehiclePlate = "29C-886.12",
                    Status = TransferOrderStatus.InTransit,
                    CreatedById = mgrHnId,
                    CreatedAt = trfInTransitCreated,
                    ApprovedById = fallbackUserId,
                    ApprovedAt = trfInTransitApproved,
                    ShippedById = staffDcId,
                    ShippedAt = trfInTransitShipped,
                    Items =
                    {
                        new TransferOrderItem
                        {
                            ProductId = ricProduct.Id,
                            BatchId = ricBatch.Id,
                            RequestedQuantity = 30,
                            ShippedQuantity = 30
                        }
                    }
                };

                // 2. Pending-Approval urgent transfer (DC-NORTH -> SM-TN01) for Maker-Checker dashboard workflow
                var trfPendingCreated = DateTime.UtcNow.AddHours(-2);
                var trfPending = new TransferOrder
                {
                    Code = $"TRF-{today:yyyyMMdd}-0001",
                    FromFacilityId = dcNorthFac.Id,
                    ToFacilityId = smTnFac.Id,
                    IsUrgent = true,
                    Reason = "Urgent replenishment for Thai Nguyen low mineral water stock",
                    Status = TransferOrderStatus.PendingApproval,
                    CreatedById = mgrTnId,
                    CreatedAt = trfPendingCreated,
                    Items =
                    {
                        new TransferOrderItem
                        {
                            ProductId = bevProduct.Id,
                            RequestedQuantity = 40
                        }
                    }
                };

                db.TransferOrders.AddRange(trfInTransit, trfPending);
                await db.SaveChangesAsync();

                var dcRicQtyAfter = stockLotQtyByKey.TryGetValue((dcNorthFac.Id, ricBatch.Id), out var dcRicOnHand)
                    ? dcRicOnHand
                    : 200;

                db.StockMovements.Add(new StockMovement
                {
                    FacilityId = dcNorthFac.Id,
                    ProductId = ricProduct.Id,
                    BatchId = ricBatch.Id,
                    MovementType = MovementType.TransferOut,
                    QuantityChange = -30,
                    QuantityBefore = dcRicQtyAfter + 30,
                    QuantityAfter = dcRicQtyAfter,
                    DocumentType = nameof(TransferOrder),
                    DocumentId = trfInTransit.Id,
                    DocumentCode = trfInTransit.Code,
                    CreatedById = staffDcId,
                    CreatedAt = trfInTransitShipped,
                    Note = $"Transferred to {smHnFac.Code}"
                });

                db.DocumentStatusLogs.AddRange(
                    new DocumentStatusLog
                    {
                        DocumentType = nameof(TransferOrder),
                        DocumentId = trfInTransit.Id,
                        FromStatus = "New",
                        ToStatus = TransferOrderStatus.PendingApproval.ToString(),
                        ChangedById = mgrHnId,
                        ChangedAt = trfInTransitCreated,
                        Note = "Created and submitted for Supply Chain Manager approval."
                    },
                    new DocumentStatusLog
                    {
                        DocumentType = nameof(TransferOrder),
                        DocumentId = trfInTransit.Id,
                        FromStatus = TransferOrderStatus.PendingApproval.ToString(),
                        ToStatus = TransferOrderStatus.Approved.ToString(),
                        ChangedById = fallbackUserId,
                        ChangedAt = trfInTransitApproved,
                        Note = "Approved and reserved stock lots in FEFO order."
                    },
                    new DocumentStatusLog
                    {
                        DocumentType = nameof(TransferOrder),
                        DocumentId = trfInTransit.Id,
                        FromStatus = TransferOrderStatus.Approved.ToString(),
                        ToStatus = TransferOrderStatus.InTransit.ToString(),
                        ChangedById = staffDcId,
                        ChangedAt = trfInTransitShipped,
                        Note = $"Shipped 30 unit(s) to {smHnFac.Code}. Carrier: {trfInTransit.CarrierName}, Plate: {trfInTransit.VehiclePlate}."
                    },
                    new DocumentStatusLog
                    {
                        DocumentType = nameof(TransferOrder),
                        DocumentId = trfPending.Id,
                        FromStatus = "New",
                        ToStatus = TransferOrderStatus.PendingApproval.ToString(),
                        ChangedById = mgrTnId,
                        ChangedAt = trfPendingCreated,
                        Note = "Created and submitted for Supply Chain Manager approval."
                    }
                );

                await db.SaveChangesAsync();
            }
        }
    }
}
