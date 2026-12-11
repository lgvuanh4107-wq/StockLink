using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;

namespace StockLink.Controllers.Api
{
    [ApiController]
    [Route("api/pos")]
    [AllowAnonymous]
    public class PosApiController : ControllerBase
    {
        private const string ApiKeyHeaderName = "X-Api-Key";
        private const string DocType = nameof(StockIssue);

        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;

        public PosApiController(AppDbContext context, IConfiguration configuration)
        {
            _context = context;
            _configuration = configuration;
        }

        [HttpPost("daily-sales")]
        [ProducesResponseType(typeof(PosDailySaleResponse), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> RecordDailySales([FromBody] PosDailySaleRequest? req)
        {
            var providedKey = Request.Headers.TryGetValue(ApiKeyHeaderName, out var headerValues)
                ? headerValues.FirstOrDefault()
                : null;

            if (!IsValidApiKey(providedKey))
            {
                return Unauthorized(new { error = "Invalid or missing X-Api-Key header." });
            }

            if (req == null)
            {
                return BadRequest(new { error = "Request body is required." });
            }

            var facilityCode = (req.FacilityCode ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(facilityCode))
            {
                return BadRequest(new { error = "FacilityCode is required." });
            }

            if (req.Items == null || req.Items.Count == 0)
            {
                return BadRequest(new { error = "At least one sale line item is required." });
            }

            for (var i = 0; i < req.Items.Count; i++)
            {
                var item = req.Items[i];
                if (item == null || string.IsNullOrWhiteSpace(item.ProductCode))
                {
                    return BadRequest(new { error = $"Line {i + 1}: ProductCode is required." });
                }

                if (item.Quantity <= 0)
                {
                    return BadRequest(new { error = $"Line {i + 1} ('{item.ProductCode.Trim()}'): Quantity must be greater than 0." });
                }
            }

            var facility = await _context.Facilities
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Code == facilityCode);

            if (facility == null || !facility.IsActive)
            {
                return NotFound(new { error = $"Active facility '{facilityCode}' was not found." });
            }

            if (facility.Type != FacilityType.Supermarket)
            {
                return BadRequest(new
                {
                    error = $"Facility '{facility.Code}' ({facility.Name}) is not a Supermarket. POS daily sales are only valid for Supermarkets."
                });
            }

            var actorUserId = await ResolveActorUserIdAsync(facility.Id);
            if (string.IsNullOrEmpty(actorUserId))
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    error = "No user account found to attribute the POS stock issue."
                });
            }

            var groupedItems = req.Items
                .GroupBy(i => i.ProductCode.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    ProductCode = g.Key,
                    Quantity = g.Sum(x => x.Quantity)
                })
                .ToList();

            var vietnamToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var requestedCodes = groupedItems.Select(g => g.ProductCode).ToList();
                var activeProducts = await _context.Products
                    .AsNoTracking()
                    .Where(p => p.IsActive && requestedCodes.Contains(p.Code))
                    .ToListAsync();

                var productsByCode = activeProducts
                    .ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);

                foreach (var line in groupedItems)
                {
                    if (!productsByCode.ContainsKey(line.ProductCode))
                    {
                        await tx.RollbackAsync();
                        return BadRequest(new
                        {
                            error = $"Product '{line.ProductCode}' does not exist or is inactive."
                        });
                    }
                }

                var now = DateTime.UtcNow;
                var code = await GenerateIssueCodeAsync(vietnamToday);
                var reason = $"POS API sync{(string.IsNullOrWhiteSpace(req.ExternalReference) ? "" : $" ({req.ExternalReference.Trim()})")}";
                if (reason.Length > 500)
                {
                    reason = reason[..500];
                }

                var issue = new StockIssue
                {
                    Code = code,
                    FacilityId = facility.Id,
                    IssueType = IssueType.DailySale,
                    Status = DocumentStatus.Completed,
                    Reason = reason,
                    CreatedById = actorUserId,
                    CreatedAt = now,
                    ApprovedById = actorUserId,
                    ApprovedAt = now
                };

                var pendingMovements = new List<(int ProductId, int BatchId, int DeductedQty, int QtyBefore, int QtyAfter)>();
                var lotAllocations = new List<PosLotAllocationDto>();

                foreach (var line in groupedItems)
                {
                    var product = productsByCode[line.ProductCode];

                    var fefoLots = await _context.StockLots
                        .Include(sl => sl.Batch)
                        .Where(sl =>
                            sl.FacilityId == facility.Id &&
                            sl.Batch != null &&
                            sl.Batch.ProductId == product.Id &&
                            sl.Batch.ExpiryDate >= vietnamToday &&
                            (sl.QuantityOnHand - sl.QuantityReserved) > 0)
                        .OrderBy(sl => sl.Batch!.ExpiryDate)
                        .ThenBy(sl => sl.Batch!.Id)
                        .ToListAsync();

                    var totalAvailable = fefoLots.Sum(sl => sl.QuantityOnHand - sl.QuantityReserved);
                    if (totalAvailable < line.Quantity)
                    {
                        await tx.RollbackAsync();
                        return BadRequest(new
                        {
                            error = $"Insufficient non-expired available stock for '{product.Code} — {product.Name}' at '{facility.Code}'. Requested: {line.Quantity}, Available: {totalAvailable}.",
                            productCode = product.Code,
                            requestedQuantity = line.Quantity,
                            availableQuantity = totalAvailable
                        });
                    }

                    var remaining = line.Quantity;
                    foreach (var lot in fefoLots)
                    {
                        if (remaining <= 0)
                        {
                            break;
                        }

                        var availInLot = lot.QuantityOnHand - lot.QuantityReserved;
                        var deduct = Math.Min(remaining, availInLot);
                        if (deduct <= 0)
                        {
                            continue;
                        }

                        var qtyBefore = lot.QuantityOnHand;
                        lot.QuantityOnHand -= deduct;
                        var qtyAfter = lot.QuantityOnHand;
                        remaining -= deduct;

                        issue.Items.Add(new StockIssueItem
                        {
                            ProductId = product.Id,
                            BatchId = lot.BatchId,
                            Quantity = deduct,
                            UnitCost = lot.Batch!.UnitCost,
                            Note = $"Auto-FEFO ({lot.Batch.BatchNumber}, Exp {lot.Batch.ExpiryDate:yyyy-MM-dd})"
                        });

                        pendingMovements.Add((product.Id, lot.BatchId, deduct, qtyBefore, qtyAfter));

                        lotAllocations.Add(new PosLotAllocationDto
                        {
                            ProductCode = product.Code,
                            BatchNumber = lot.Batch.BatchNumber,
                            ExpiryDate = lot.Batch.ExpiryDate,
                            DeductedQuantity = deduct,
                            UnitCost = lot.Batch.UnitCost
                        });
                    }
                }

                issue.TotalValue = issue.Items.Sum(i => i.Quantity * i.UnitCost);
                _context.StockIssues.Add(issue);
                await _context.SaveChangesAsync();

                foreach (var pm in pendingMovements)
                {
                    _context.StockMovements.Add(new StockMovement
                    {
                        FacilityId = facility.Id,
                        ProductId = pm.ProductId,
                        BatchId = pm.BatchId,
                        MovementType = MovementType.Sale,
                        QuantityChange = -pm.DeductedQty,
                        QuantityBefore = pm.QtyBefore,
                        QuantityAfter = pm.QtyAfter,
                        DocumentType = DocType,
                        DocumentId = issue.Id,
                        DocumentCode = issue.Code,
                        CreatedById = actorUserId,
                        CreatedAt = now,
                        Note = reason
                    });
                }

                var statusNote = $"{reason} — recorded end-of-day sales with automatic FEFO deduction.";
                if (statusNote.Length > 500)
                {
                    statusNote = statusNote[..500];
                }

                _context.DocumentStatusLogs.Add(new DocumentStatusLog
                {
                    DocumentType = DocType,
                    DocumentId = issue.Id,
                    FromStatus = "New",
                    ToStatus = DocumentStatus.Completed.ToString(),
                    ChangedById = actorUserId,
                    ChangedAt = now,
                    Note = statusNote
                });

                _context.AuditLogs.Add(new AuditLog
                {
                    UserId = actorUserId,
                    Action = "PosApiSync",
                    EntityName = nameof(StockIssue),
                    EntityId = issue.Id.ToString(),
                    Details = $"POS API synced DailySale {issue.Code} for {facility.Code} ({lotAllocations.Count} FEFO lot allocation(s), Total={issue.TotalValue:N0} VND).",
                    CreatedAt = now
                });

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                var response = new PosDailySaleResponse
                {
                    IssueCode = issue.Code,
                    FacilityCode = facility.Code,
                    TotalValue = issue.TotalValue,
                    LotAllocations = lotAllocations
                };

                return Created($"/Issues/Details/{issue.Id}", response);
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync();
                return Conflict(new
                {
                    error = "Concurrency conflict: stock lot quantities changed while processing POS sales. Please retry."
                });
            }
        }

        private bool IsValidApiKey(string? providedKey)
        {
            var expectedKey = _configuration["PosApi:ApiKey"];
            if (string.IsNullOrWhiteSpace(expectedKey) || string.IsNullOrEmpty(providedKey))
            {
                return false;
            }

            var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedKey));
            var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expectedKey));
            return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
        }

        private async Task<string?> ResolveActorUserIdAsync(int facilityId)
        {
            var facilityUserId = await _context.Users
                .AsNoTracking()
                .Where(u => u.IsActive && u.FacilityId == facilityId)
                .OrderBy(u => u.Email)
                .Select(u => u.Id)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrEmpty(facilityUserId))
            {
                return facilityUserId;
            }

            var chainUserId = await _context.Users
                .AsNoTracking()
                .Where(u => u.IsActive && u.Email == "chain@stocklink.com")
                .Select(u => u.Id)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrEmpty(chainUserId))
            {
                return chainUserId;
            }

            var firstActiveUserId = await _context.Users
                .AsNoTracking()
                .Where(u => u.IsActive)
                .OrderBy(u => u.Id)
                .Select(u => u.Id)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrEmpty(firstActiveUserId))
            {
                return firstActiveUserId;
            }

            return await _context.Users
                .AsNoTracking()
                .OrderBy(u => u.Id)
                .Select(u => u.Id)
                .FirstOrDefaultAsync();
        }

        private async Task<string> GenerateIssueCodeAsync(DateOnly today)
        {
            var prefix = $"ISS-{today:yyyyMMdd}-";
            var latestCode = await _context.StockIssues
                .AsNoTracking()
                .Where(i => i.Code.StartsWith(prefix))
                .OrderByDescending(i => i.Code)
                .Select(i => i.Code)
                .FirstOrDefaultAsync();

            var nextSeq = 1;
            if (!string.IsNullOrEmpty(latestCode) && latestCode.Length > prefix.Length)
            {
                var suffix = latestCode.Substring(prefix.Length);
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    nextSeq = parsed + 1;
                }
            }

            return $"{prefix}{nextSeq:D4}";
        }
    }

    public class PosDailySaleRequest
    {
        public string FacilityCode { get; set; } = string.Empty;
        public string? ExternalReference { get; set; }
        public List<PosSaleLineDto> Items { get; set; } = new();
    }

    public class PosSaleLineDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public int Quantity { get; set; }
    }

    public class PosDailySaleResponse
    {
        public string IssueCode { get; set; } = string.Empty;
        public string FacilityCode { get; set; } = string.Empty;
        public decimal TotalValue { get; set; }
        public List<PosLotAllocationDto> LotAllocations { get; set; } = new();
    }

    public class PosLotAllocationDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public string BatchNumber { get; set; } = string.Empty;
        public DateOnly ExpiryDate { get; set; }
        public int DeductedQuantity { get; set; }
        public decimal UnitCost { get; set; }
    }
}
