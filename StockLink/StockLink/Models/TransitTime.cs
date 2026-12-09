using System.ComponentModel.DataAnnotations;

namespace StockLink.Models
{
    public class TransitTime
    {
        public int Id { get; set; }

        public int FromFacilityId { get; set; }
        public Facility? FromFacility { get; set; }

        public int ToFacilityId { get; set; }
        public Facility? ToFacility { get; set; }

        [Range(0, 999.99, ErrorMessage = "Transit days must be non-negative.")]
        public decimal TransitDays { get; set; }
    }
}
