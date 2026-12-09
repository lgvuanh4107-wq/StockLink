using System.ComponentModel.DataAnnotations;
using StockLink.Models.Enums;

namespace StockLink.Models
{
    public class Product
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Product code is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        [Display(Name = "Product Code")]
        public string Code { get; set; } = string.Empty;

        [StringLength(50, ErrorMessage = "Maximum {1} characters.")]
        public string? Barcode { get; set; }

        [Required(ErrorMessage = "Product name is required.")]
        [StringLength(150, ErrorMessage = "Maximum {1} characters.")]
        [Display(Name = "Product Name")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Category")]
        public int CategoryId { get; set; }
        public Category? Category { get; set; }

        [Required(ErrorMessage = "Unit is required.")]
        [StringLength(30, ErrorMessage = "Maximum {1} characters.")]
        public string Unit { get; set; } = string.Empty;

        [Display(Name = "Storage Type")]
        public StorageType StorageType { get; set; } = StorageType.Ambient;

        [Range(1, 36500, ErrorMessage = "Standard shelf life must be greater than 0.")]
        [Display(Name = "Standard Shelf Life (Days)")]
        public int StandardShelfLifeDays { get; set; }

        [Range(1, 36500, ErrorMessage = "Expiry warning window must be at least 1 day.")]
        [Display(Name = "Expiry Warning (Days)")]
        public int ExpiryWarningDays { get; set; }

        [Range(0, 1000000000, ErrorMessage = "Reference cost must be 0 or greater.")]
        [Display(Name = "Reference Cost (VND)")]
        public decimal ReferenceCost { get; set; }

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        public ICollection<FacilityProductSetting> FacilitySettings { get; set; } = new List<FacilityProductSetting>();
        public ICollection<Batch> Batches { get; set; } = new List<Batch>();
    }
}
