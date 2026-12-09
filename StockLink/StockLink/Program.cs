using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Database (EF Core + SQL Server)
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("StockLinkContext")));

// 2. ASP.NET Core Identity (custom ApplicationUser + IdentityRole)
builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(2);
    options.SlidingExpiration = true;
});

// 3. Role & Facility-Based Security Services and Authorization Policies
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IInventoryAnalyticsService, InventoryAnalyticsService>();
builder.Services.Configure<GeminiApiOptions>(builder.Configuration.GetSection(GeminiApiOptions.SectionName));
builder.Services.AddHttpClient("Gemini", client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddScoped<IAiQueryService, AiQueryService>();

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole(AppRoles.SystemAdmin));

    options.AddPolicy("ManageMasterData", policy =>
        policy.RequireRole(AppRoles.SystemAdmin, AppRoles.SupplyChainManager));

    options.AddPolicy("ChainWideApprove", policy =>
        policy.RequireRole(AppRoles.SupplyChainManager));

    options.AddPolicy("OperationalAccess", policy =>
        policy.RequireRole(AppRoles.SupplyChainManager, AppRoles.FacilityManager, AppRoles.WarehouseStaff));

    options.AddPolicy("ReadOnlyChainOrFacility", policy =>
        policy.RequireRole(
            AppRoles.SystemAdmin,
            AppRoles.SupplyChainManager,
            AppRoles.FacilityManager,
            AppRoles.WarehouseStaff,
            AppRoles.Accountant));
});

// 4. MVC (English-only)
builder.Services.AddControllersWithViews();

var app = builder.Build();

// 5. Apply migrations and seed core roles + default SystemAdmin account
using (var scope = app.Services.CreateScope())
{
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
