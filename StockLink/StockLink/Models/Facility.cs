using System.ComponentModel.DataAnnotations;
using StockLink.Models.Enums;

namespace StockLink.Models
{
    public class Facility
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Facility code is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string Code { get; set; } = string.Empty;

        [Required(ErrorMessage = "Facility name is required.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        public string Name { get; set; } = string.Empty;

        public FacilityType Type { get; set; }

        [Required(ErrorMessage = "Province is required.")]
        [StringLength(100, ErrorMessage = "Maximum {1} characters.")]
        public string Province { get; set; } = string.Empty;

        public Region Region { get; set; }

        [Required(ErrorMessage = "Address is required.")]
        [StringLength(250, ErrorMessage = "Maximum {1} characters.")]
        public string Address { get; set; } = string.Empty;

        public bool HasChilledStorage { get; set; }
        public bool HasFrozenStorage { get; set; }
        public bool IsActive { get; set; } = true;

        public ICollection<ApplicationUser> Users { get; set; } = new List<ApplicationUser>();
        public ICollection<FacilityProductSetting> ProductSettings { get; set; } = new List<FacilityProductSetting>();
        public ICollection<StockLot> StockLots { get; set; } = new List<StockLot>();
    }
}
