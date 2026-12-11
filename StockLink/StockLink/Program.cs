using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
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

    var defaultOnRedirectToLogin = options.Events.OnRedirectToLogin;
    options.Events.OnRedirectToLogin = async ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"error\":\"Unauthorized\"}");
            return;
        }

        if (defaultOnRedirectToLogin is not null)
        {
            await defaultOnRedirectToLogin(ctx);
        }
        else
        {
            ctx.Response.Redirect(ctx.RedirectUri);
        }
    };

    var defaultOnRedirectToAccessDenied = options.Events.OnRedirectToAccessDenied;
    options.Events.OnRedirectToAccessDenied = async ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"error\":\"Forbidden\"}");
            return;
        }

        if (defaultOnRedirectToAccessDenied is not null)
        {
            await defaultOnRedirectToAccessDenied(ctx);
        }
        else
        {
            ctx.Response.Redirect(ctx.RedirectUri);
        }
    };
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

// 4. MVC & Swagger/OpenAPI (English-only)
builder.Services.AddControllersWithViews();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "StockLink Supply Chain & Inventory API",
        Version = "v1"
    });

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Description = "POS API Key authentication via X-Api-Key header.",
        Name = "X-Api-Key",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "ApiKey"
                }
            },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// 5. Apply migrations and seed core roles + default SystemAdmin account
using (var scope = app.Services.CreateScope())
{
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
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
