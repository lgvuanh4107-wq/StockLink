namespace StockLink.Models.Enums
{
    public enum TransferOrderStatus
    {
        Draft = 0,
        PendingApproval = 1,
        Approved = 2,
        InTransit = 3,
        Received = 4,
        ReceivedWithDiscrepancy = 5,
        Rejected = 6,
        Cancelled = 7
    }
}
