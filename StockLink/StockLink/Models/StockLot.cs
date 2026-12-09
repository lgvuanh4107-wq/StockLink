using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace StockLink.Models
{
    public class StockLot
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }
        public Facility? Facility { get; set; }

        public int BatchId { get; set; }
        public Batch? Batch { get; set; }

        public int QuantityOnHand { get; set; }
        public int QuantityReserved { get; set; }

        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        [NotMapped]
        public int QuantityAvailable => QuantityOnHand - QuantityReserved;
    }
}
