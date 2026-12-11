using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Services;

namespace StockLink.Controllers.Api
{
    [ApiController]
    [Route("api/inventory")]
    [Authorize(Policy = "ReadOnlyChainOrFacility")]
    public class InventoryApiController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public InventoryApiController(AppDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        [HttpGet("availability")]
        [ProducesResponseType(typeof(InventoryAvailabilityResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetAvailability([FromQuery] int facilityId, [FromQuery] int productId)
        {
            if (!_currentUser.IsChainWideRole && _currentUser.FacilityId != facilityId)
            {
                return Forbid();
            }

            if (facilityId <= 0 || productId <= 0)
            {
                return BadRequest(new { error = "Valid facilityId and productId are required." });
            }

            var vietnamToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

            var availableLots = await _context.StockLots
                .AsNoTracking()
                .Where(sl =>
                    sl.FacilityId == facilityId &&
                    sl.Batch != null &&
                    sl.Batch.ProductId == productId &&
                    sl.Batch.ExpiryDate >= vietnamToday &&
                    (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                .Select(sl => sl.QuantityOnHand - sl.QuantityReserved)
                .ToListAsync();

            return Ok(new InventoryAvailabilityResponse
            {
                FacilityId = facilityId,
                ProductId = productId,
                AvailableQuantity = availableLots.Sum(),
                ActiveLotCount = availableLots.Count
            });
        }

        [HttpGet("lookup")]
        [ProducesResponseType(typeof(InventoryLookupResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Lookup([FromQuery] string? code, [FromQuery] int? facilityId)
        {
            int? effectiveFacilityId;
            if (!_currentUser.IsChainWideRole)
            {
                if (!_currentUser.FacilityId.HasValue)
                {
                    return Forbid();
                }

                if (facilityId.HasValue && facilityId.Value != _currentUser.FacilityId.Value)
                {
                    return Forbid();
                }

                effectiveFacilityId = _currentUser.FacilityId.Value;
            }
            else
            {
                effectiveFacilityId = facilityId;
            }

            var normalizedCode = (code ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(normalizedCode))
            {
                return BadRequest(new { error = "Code is required." });
            }

            string? qrProductCode = null;
            string? qrBatchNumber = null;

            if (normalizedCode.StartsWith("SL|", StringComparison.OrdinalIgnoreCase))
            {
                var segments = normalizedCode.Split('|');
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[1]))
                {
                    qrProductCode = segments[1].Trim();
                }

                if (segments.Length >= 3 && !string.IsNullOrWhiteSpace(segments[2]))
                {
                    qrBatchNumber = segments[2].Trim();
                }

                if (string.IsNullOrEmpty(qrProductCode) && string.IsNullOrEmpty(qrBatchNumber))
                {
                    return BadRequest(new { error = "Invalid QR code format. Expected SL|<ProductCode>|<BatchNumber>." });
                }
            }

            var query = _context.StockLots
                .AsNoTracking()
                .Where(sl =>
                    sl.QuantityOnHand > 0 &&
                    sl.Facility != null &&
                    sl.Batch != null &&
                    sl.Batch.Product != null);

            if (effectiveFacilityId.HasValue)
            {
                var scopedFacilityId = effectiveFacilityId.Value;
                query = query.Where(sl => sl.FacilityId == scopedFacilityId);
            }

            if (!string.IsNullOrEmpty(qrProductCode) && !string.IsNullOrEmpty(qrBatchNumber))
            {
                query = query.Where(sl =>
                    sl.Batch!.Product!.Code == qrProductCode &&
                    sl.Batch.BatchNumber == qrBatchNumber);
            }
            else if (!string.IsNullOrEmpty(qrProductCode))
            {
                query = query.Where(sl =>
                    sl.Batch!.Product!.Code == qrProductCode ||
                    sl.Batch.BatchNumber == qrProductCode ||
                    (sl.Batch.Product.Barcode != null && sl.Batch.Product.Barcode == qrProductCode));
            }
            else
            {
                query = query.Where(sl =>
                    sl.Batch!.BatchNumber == normalizedCode ||
                    sl.Batch.Product!.Code == normalizedCode ||
                    (sl.Batch.Product.Barcode != null && sl.Batch.Product.Barcode == normalizedCode));
            }

            var lots = await query
                .OrderBy(sl => sl.Batch!.ExpiryDate)
                .ThenBy(sl => sl.Batch!.Id)
                .ThenBy(sl => sl.Facility!.Code)
                .Select(sl => new InventoryLotLookupItemDto
                {
                    StockLotId = sl.Id,
                    FacilityId = sl.FacilityId,
                    FacilityCode = sl.Facility!.Code,
                    FacilityName = sl.Facility.Name,
                    ProductId = sl.Batch!.ProductId,
                    ProductCode = sl.Batch.Product!.Code,
                    ProductName = sl.Batch.Product.Name,
                    Barcode = sl.Batch.Product.Barcode,
                    Unit = sl.Batch.Product.Unit,
                    BatchId = sl.BatchId,
                    BatchNumber = sl.Batch.BatchNumber,
                    ExpiryDate = sl.Batch.ExpiryDate,
                    UnitCost = sl.Batch.UnitCost,
                    QuantityOnHand = sl.QuantityOnHand,
                    QuantityReserved = sl.QuantityReserved,
                    QuantityAvailable = sl.QuantityOnHand - sl.QuantityReserved
                })
                .ToListAsync();

            return Ok(new InventoryLookupResponse
            {
                Query = normalizedCode,
                ParsedProductCode = qrProductCode,
                ParsedBatchNumber = qrBatchNumber,
                Count = lots.Count,
                Lots = lots
            });
        }
    }

    public class InventoryAvailabilityResponse
    {
        public int FacilityId { get; set; }
        public int ProductId { get; set; }
        public int AvailableQuantity { get; set; }
        public int ActiveLotCount { get; set; }
    }

    public class InventoryLookupResponse
    {
        public string Query { get; set; } = string.Empty;
        public string? ParsedProductCode { get; set; }
        public string? ParsedBatchNumber { get; set; }
        public int Count { get; set; }
        public List<InventoryLotLookupItemDto> Lots { get; set; } = new();
    }

    public class InventoryLotLookupItemDto
    {
        public int StockLotId { get; set; }
        public int FacilityId { get; set; }
        public string FacilityCode { get; set; } = string.Empty;
        public string FacilityName { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Barcode { get; set; }
        public string Unit { get; set; } = string.Empty;
        public int BatchId { get; set; }
        public string BatchNumber { get; set; } = string.Empty;
        public DateOnly ExpiryDate { get; set; }
        public decimal UnitCost { get; set; }
        public int QuantityOnHand { get; set; }
        public int QuantityReserved { get; set; }
        public int QuantityAvailable { get; set; }
    }
}
