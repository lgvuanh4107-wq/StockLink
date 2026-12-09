using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace StockLink.Models
{
    public class ApplicationUser : IdentityUser
    {
        [Required(ErrorMessage = "Full name is required.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        public string FullName { get; set; } = string.Empty;

        public int? FacilityId { get; set; }
        public Facility? Facility { get; set; }

        public bool IsActive { get; set; } = true;
    }
}
