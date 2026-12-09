using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace StockLink.ViewModels
{
    public class UserRowViewModel
    {
        public string Id { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Roles { get; set; } = string.Empty;
        public string FacilityName { get; set; } = "Chain-Wide";
        public bool IsActive { get; set; }
        public bool IsSelf { get; set; }
    }

    public class UsersIndexViewModel
    {
        public string? Search { get; set; }
        public string? Role { get; set; }
        public int? FacilityId { get; set; }
        public bool? IsActive { get; set; }
        public List<UserRowViewModel> Users { get; set; } = new();
        public SelectList? Facilities { get; set; }
    }

    public class UserFormViewModel
    {
        public string? Id { get; set; }

        [Required(ErrorMessage = "Full name is required.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(256)]
        public string Email { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [StringLength(100, ErrorMessage = "Maximum {1} characters.")]
        public string? Password { get; set; }

        [Required(ErrorMessage = "Role is required.")]
        public string Role { get; set; } = string.Empty;

        [Display(Name = "Assigned Facility")]
        public int? FacilityId { get; set; }

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        public bool IsEdit => !string.IsNullOrEmpty(Id);

        public SelectList? Roles { get; set; }
        public SelectList? Facilities { get; set; }
    }
}
