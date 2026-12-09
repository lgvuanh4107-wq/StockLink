using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.Services
{
    public class CurrentUserService : ICurrentUserService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly AppDbContext _dbContext;

        private bool _isLoaded;
        private bool _isAuthenticated;
        private string? _userId;
        private string _fullName = string.Empty;
        private string _role = string.Empty;
        private int? _facilityId;
        private FacilityType? _facilityType;
        private string? _facilityName;

        public CurrentUserService(IHttpContextAccessor httpContextAccessor, AppDbContext dbContext)
        {
            _httpContextAccessor = httpContextAccessor;
            _dbContext = dbContext;
        }

        public bool IsAuthenticated
        {
            get
            {
                EnsureLoaded();
                return _isAuthenticated;
            }
        }

        public string? UserId
        {
            get
            {
                EnsureLoaded();
                return _userId;
            }
        }

        public string FullName
        {
            get
            {
                EnsureLoaded();
                return _fullName;
            }
        }

        public string Role
        {
            get
            {
                EnsureLoaded();
                return _role;
            }
        }

        public int? FacilityId
        {
            get
            {
                EnsureLoaded();
                return _facilityId;
            }
        }

        public FacilityType? FacilityType
        {
            get
            {
                EnsureLoaded();
                return _facilityType;
            }
        }

        public string? FacilityName
        {
            get
            {
                EnsureLoaded();
                return _facilityName;
            }
        }

        public bool IsSystemAdmin => Role == AppRoles.SystemAdmin;
        public bool IsSupplyChainManager => Role == AppRoles.SupplyChainManager;
        public bool IsFacilityManager => Role == AppRoles.FacilityManager;
        public bool IsWarehouseStaff => Role == AppRoles.WarehouseStaff;
        public bool IsAccountant => Role == AppRoles.Accountant;
        public bool IsChainWideRole => IsSystemAdmin || IsSupplyChainManager || IsAccountant;

        private void EnsureLoaded()
        {
            if (_isLoaded)
            {
                return;
            }

            _isLoaded = true;

            var principal = _httpContextAccessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true)
            {
                return;
            }

            _isAuthenticated = true;
            _userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            _role = AppRoles.All.FirstOrDefault(principal.IsInRole)
                ?? principal.FindFirstValue(ClaimTypes.Role)
                ?? string.Empty;

            if (string.IsNullOrEmpty(_userId))
            {
                return;
            }

            var userInfo = _dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == _userId)
                .Select(u => new
                {
                    u.FullName,
                    u.FacilityId,
                    FacilityName = u.Facility != null ? u.Facility.Name : null,
                    FacilityType = u.Facility != null ? (FacilityType?)u.Facility.Type : null
                })
                .FirstOrDefault();

            if (userInfo == null)
            {
                return;
            }

            _fullName = userInfo.FullName;
            _facilityId = userInfo.FacilityId;
            _facilityName = userInfo.FacilityName;
            _facilityType = userInfo.FacilityType;
        }
    }
}
