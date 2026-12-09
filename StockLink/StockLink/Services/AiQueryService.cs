using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StockLink.Data;
using StockLink.Models;
using StockLink.Models.Enums;
using StockLink.ViewModels;

namespace StockLink.Services
{
    public partial class AiQueryService : IAiQueryService
    {
        private static readonly string[] ShortageKeywords = { "shortage", "low", "critical", "out of stock", "need", "replenish", "missing", "run out", "running out", "stockout" };
        private static readonly string[] ExpiryKeywords = { "expir", "near expiry", "shelf life", "fefo", "spoil", "old batch", "dispose", "expire" };
        private static readonly string[] SurplusKeywords = { "surplus", "excess", "donor", "transfer", "move", "send", "supply", "overstock" };
        private static readonly string[] SurgeKeywords = { "surge", "spike", "fast", "velocity", "selling", "demand", "trend", "popular", "sales" };
        private static readonly string[] PendingKeywords = { "pending", "approval", "approve", "in transit", "status", "document", "receipt", "stocktake", "waiting" };
        private static readonly string[] LookupKeywords = { "stock", "how much", "how many", "inventory", "available", "check", "quantity", "on hand" };

        private static readonly HashSet<string> GenericProductTokens = new()
        {
            "instant", "fresh", "pack", "bag", "box", "bottle", "can", "the", "and", "of", "with", "premium", "classic", "frozen", "chilled", "pure"
        };

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IInventoryAnalyticsService _analytics;

        private readonly GeminiApiOptions _geminiOptions;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<AiQueryService> _logger;

        public AiQueryService(
            AppDbContext context,
            ICurrentUserService currentUser,
            IInventoryAnalyticsService analytics,
            IOptions<GeminiApiOptions> geminiOptions,
            IHttpClientFactory httpClientFactory,
            ILogger<AiQueryService> logger)
        {
            _context = context;
            _currentUser = currentUser;
            _analytics = analytics;
            _geminiOptions = geminiOptions.Value;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        private bool IsScoped => !_currentUser.IsChainWideRole;

        public string GetScopeLabel() => IsScoped
            ? $"Scoped to: {_currentUser.FacilityName ?? "your facility"}"
            : "All facilities (GreenMart chain)";

        // ---------- Text helpers ----------

        private static string Normalize(string input)
        {
            var d = input.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var ch in d)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static string Compact(string input) => Normalize(input).Replace(" ", "");

        private static string Stem(string t) => t.Length > 3 && t.EndsWith('s') ? t[..^1] : t;

        private static int CountHits(string normalizedQuery, string[] keywords) =>
            keywords.Count(k => Regex.IsMatch(normalizedQuery, @"\b" + Regex.Escape(k)));

        private static string Num(int v) => v.ToString("N0", CultureInfo.InvariantCulture);
        private static string Dec(decimal v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        private static AiCell C(string text, string? url = null, string? badge = null, bool end = false, bool hi = false) =>
            new() { Text = text, Url = url, BadgeClass = badge, AlignEnd = end, Highlight = hi };

        private static string StatusLabel(StockHealthStatus s) => s switch
        {
            StockHealthStatus.OutOfStock => "Out of Stock",
            StockHealthStatus.CriticalLow => "Critical Low",
            StockHealthStatus.LowStock => "Low Stock",
            StockHealthStatus.Optimal => "Optimal",
            StockHealthStatus.Surplus => "Surplus",
            _ => s.ToString()
        };

        private static string StatusBadge(StockHealthStatus s) => s switch
        {
            StockHealthStatus.OutOfStock => "bg-danger",
            StockHealthStatus.CriticalLow => "bg-warning text-dark",
            StockHealthStatus.LowStock => "bg-info text-dark",
            StockHealthStatus.Optimal => "bg-success",
            StockHealthStatus.Surplus => "bg-primary",
            _ => "bg-secondary"
        };

        private static string Dos(decimal? d) => d.HasValue ? $"{Dec(d.Value)} d" : "-";

        // ---------- Entity extraction ----------

        private sealed class Entities
        {
            public List<Product> Products { get; } = new();
            public List<Facility> Facilities { get; } = new();
            public HashSet<int> ProductIds => Products.Select(p => p.Id).ToHashSet();
            public HashSet<int> FacilityIds => Facilities.Select(f => f.Id).ToHashSet();
        }

        private async Task<Entities> ExtractEntitiesAsync(string question)
        {
            var result = new Entities();
            var norm = Normalize(question);
            var compact = norm.Replace(" ", "");
            var queryTokens = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Stem).ToHashSet();

            var products = await _context.Products.AsNoTracking().Where(p => p.IsActive).ToListAsync();
            var scored = new List<(Product P, int Score)>();
            foreach (var p in products)
            {
                var score = 0;
                var codeCompact = Compact(p.Code);
                if (codeCompact.Length >= 3 && compact.Contains(codeCompact)) score += 10;

                var nameNorm = Normalize(p.Name);
                if (nameNorm.Length > 0 && norm.Contains(nameNorm)) score += 10;

                var tokens = nameNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length >= 3 && !t.Any(char.IsDigit) && !GenericProductTokens.Contains(t))
                    .Select(Stem)
                    .Distinct();
                score += tokens.Count(queryTokens.Contains);

                if (score > 0) scored.Add((p, score));
            }
            if (scored.Count > 0)
            {
                var max = scored.Max(s => s.Score);
                result.Products.AddRange(scored.Where(s => s.Score == max).Select(s => s.P));
            }

            if (!IsScoped)
            {
                var facilities = await _context.Facilities.AsNoTracking().Where(f => f.IsActive).ToListAsync();
                foreach (var f in facilities)
                {
                    var code = Compact(f.Code);
                    var name = Compact(f.Name);
                    var province = Compact(f.Province);
                    if (province.EndsWith("city")) province = province[..^4];

                    var hit = (code.Length >= 3 && compact.Contains(code)) ||
                              (name.Length >= 4 && compact.Contains(name)) ||
                              (province.Length >= 4 && compact.Contains(province));
                    if (hit) result.Facilities.Add(f);
                }
            }

            return result;
        }

        // ---------- Entry point ----------

        public async Task<AiQueryResult> AskAsync(string question)
        {
            if (!_geminiOptions.IsConfigured)
            {
                var offline = await AskLocalAsync(question);
                offline.EngineSource = EngineOffline;
                return offline;
            }

            var gemini = await TryAskGeminiAsync(question);
            if (gemini != null) return gemini;

            var fallback = await AskLocalAsync(question);
            fallback.EngineSource = EngineFallback;
            return fallback;
        }

        /// <summary>Deterministic D2 keyword/intent engine (offline + fallback).</summary>
        private async Task<AiQueryResult> AskLocalAsync(string question)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
            var result = new AiQueryResult { Question = question, ScopeLabel = GetScopeLabel() };

            var norm = Normalize(question);
            var entities = await ExtractEntitiesAsync(question);

            var matched = new List<string>();
            if (entities.Products.Count > 0)
                matched.Add("Product: " + string.Join(", ", entities.Products.Take(4).Select(p => p.Code)) + (entities.Products.Count > 4 ? "…" : ""));
            if (entities.Facilities.Count > 0)
                matched.Add("Facility: " + string.Join(", ", entities.Facilities.Take(4).Select(f => f.Code)));
            result.MatchedEntities = matched.Count > 0 ? string.Join(" · ", matched) : null;

            var scores = new (string Category, int Hits)[]
            {
                (AiQueryCategories.ShortageAlerts, CountHits(norm, ShortageKeywords)),
                (AiQueryCategories.ExpiryAlerts, CountHits(norm, ExpiryKeywords)),
                (AiQueryCategories.PendingWorkflows, CountHits(norm, PendingKeywords)),
                (AiQueryCategories.DemandSurge, CountHits(norm, SurgeKeywords)),
                (AiQueryCategories.SurplusAndTransfers, CountHits(norm, SurplusKeywords)),
                (AiQueryCategories.StockLookup, CountHits(norm, LookupKeywords)),
            };

            // Stable ordering above acts as the tie-break priority.
            var best = scores.OrderByDescending(s => s.Hits).First();
            string category;
            if (best.Hits > 0) category = best.Category;
            else if (entities.Products.Count > 0 || entities.Facilities.Count > 0) category = AiQueryCategories.StockLookup;
            else category = AiQueryCategories.HelpFallback;

            result.Category = category;

            switch (category)
            {
                case AiQueryCategories.ShortageAlerts: await BuildShortageAsync(result, entities); break;
                case AiQueryCategories.ExpiryAlerts: await BuildExpiryAsync(result, entities, today); break;
                case AiQueryCategories.SurplusAndTransfers: await BuildSurplusAsync(result, entities); break;
                case AiQueryCategories.DemandSurge: await BuildSurgeAsync(result, entities); break;
                case AiQueryCategories.PendingWorkflows: await BuildPendingAsync(result); break;
                case AiQueryCategories.StockLookup: await BuildStockLookupAsync(result, entities); break;
                default: BuildHelp(result); break;
            }

            return result;
        }

        private async Task<List<FacilityProductAnalyticsDto>> LoadAnalyticsAsync(Entities e)
        {
            int? scoped = IsScoped ? _currentUser.FacilityId : null;
            int? singleProduct = e.Products.Count == 1 ? e.Products[0].Id : null;
            var data = await _analytics.GetFacilityProductAnalyticsAsync(scoped, singleProduct);

            if (e.Products.Count > 1)
            {
                var ids = e.ProductIds;
                data = data.Where(a => ids.Contains(a.ProductId)).ToList();
            }
            if (e.Facilities.Count > 0)
            {
                var ids = e.FacilityIds;
                data = data.Where(a => ids.Contains(a.FacilityId)).ToList();
            }
            return data;
        }

        private string? CoordinationUrl(FacilityProductAnalyticsDto a) =>
            _currentUser.IsSupplyChainManager
                ? $"/Coordination/Index?targetFacilityId={a.FacilityId}&productId={a.ProductId}"
                : null;

        // ---------- 1. Shortage ----------

        private async Task BuildShortageAsync(AiQueryResult r, Entities e)
        {
            var data = await LoadAnalyticsAsync(e);
            var items = data
                .Where(a => a.Status <= StockHealthStatus.LowStock)
                .OrderBy(a => (int)a.Status)
                .ThenBy(a => a.DaysOfSupply ?? 0m)
                .ToList();

            var oos = items.Count(a => a.Status == StockHealthStatus.OutOfStock);
            var crit = items.Count(a => a.Status == StockHealthStatus.CriticalLow);
            var low = items.Count(a => a.Status == StockHealthStatus.LowStock);

            if (items.Count == 0)
            {
                r.Summary = "Good news — no out-of-stock, critical or low-stock items were found for this scope.";
                return;
            }

            var top = items[0];
            r.Summary = $"{items.Count} stock shortage(s) found: {oos} out of stock, {crit} critically low and {low} low. " +
                        $"Most urgent: {top.ProductName} at {top.FacilityName} ({StatusLabel(top.Status)}, {Num(top.AvailableStock)} {top.Unit} available" +
                        (top.IsDemandSurge ? ", demand surge detected" : "") + ").";

            r.Kpis.Add(new AiKpi { Label = "Out of Stock", Value = Num(oos), CssClass = "text-danger" });
            r.Kpis.Add(new AiKpi { Label = "Critical Low", Value = Num(crit), CssClass = "text-warning" });
            r.Kpis.Add(new AiKpi { Label = "Low Stock", Value = Num(low), CssClass = "text-info" });

            r.Columns = new() { "Facility", "Product", "Available", "Min / Target", "Daily Demand 3d / 7d", "Days of Supply", "Status" };
            foreach (var a in items.Take(25))
            {
                r.Rows.Add(new()
                {
                    C($"{a.FacilityCode} — {a.FacilityName}"),
                    C($"{a.ProductCode} — {a.ProductName}", CoordinationUrl(a)),
                    C($"{Num(a.AvailableStock)} {a.Unit}", end: true),
                    C($"{Num(a.MinStock)} / {Num(a.TargetStock)}", end: true),
                    C($"{Dec(a.AvgDailySales3d)} / {Dec(a.AvgDailySales7d)}" + (a.IsDemandSurge ? " ▲" : ""), end: true, hi: a.IsDemandSurge),
                    C(Dos(a.DaysOfSupply), end: true),
                    C(StatusLabel(a.Status), badge: StatusBadge(a.Status))
                });
            }

            if (_currentUser.IsSupplyChainManager)
            {
                r.Actions.Add(new AiAction { Label = "Open in Coordination", Url = CoordinationUrl(top)! });
            }
            else
            {
                r.Actions.Add(new AiAction { Label = "Create Transfer Request", Url = "/Transfers/Create" });
            }
        }

        // ---------- 2. Expiry ----------

        private async Task BuildExpiryAsync(AiQueryResult r, Entities e, DateOnly today)
        {
            var maxWarn = await _context.Products.AsNoTracking().Where(p => p.IsActive)
                .Select(p => (int?)p.ExpiryWarningDays).MaxAsync() ?? 0;
            var horizon = today.AddDays(maxWarn);

            var q = _context.StockLots.AsNoTracking()
                .Include(l => l.Facility)
                .Include(l => l.Batch!).ThenInclude(b => b.Product)
                .Where(l => l.QuantityOnHand > 0 && l.Batch != null && l.Batch.ExpiryDate <= horizon && l.Facility!.IsActive);

            if (IsScoped) { var fid = _currentUser.FacilityId; q = q.Where(l => l.FacilityId == fid); }
            if (e.Facilities.Count > 0) { var ids = e.FacilityIds; q = q.Where(l => ids.Contains(l.FacilityId)); }
            if (e.Products.Count > 0) { var ids = e.ProductIds; q = q.Where(l => ids.Contains(l.Batch!.ProductId)); }

            var lots = (await q.OrderBy(l => l.Batch!.ExpiryDate).ToListAsync())
                .Where(l => l.Batch!.ExpiryDate <= today.AddDays(l.Batch.Product?.ExpiryWarningDays ?? 0))
                .ToList();

            var expired = lots.Where(l => l.Batch!.ExpiryDate < today).ToList();
            var near = lots.Where(l => l.Batch!.ExpiryDate >= today).ToList();
            decimal Value(IEnumerable<StockLot> ls) => ls.Sum(l => l.QuantityOnHand * l.Batch!.UnitCost);

            if (lots.Count == 0)
            {
                r.Summary = "No expired or near-expiry stock lots were found for this scope.";
                return;
            }

            r.Summary = $"{expired.Count} expired lot(s) ({Num(expired.Sum(l => l.QuantityOnHand))} units, {Value(expired):N0} VND) and " +
                        $"{near.Count} near-expiry lot(s) ({Num(near.Sum(l => l.QuantityOnHand))} units, {Value(near):N0} VND). Earliest expiry first (FEFO).";

            r.Kpis.Add(new AiKpi { Label = "Expired units", Value = Num(expired.Sum(l => l.QuantityOnHand)), CssClass = "text-danger" });
            r.Kpis.Add(new AiKpi { Label = "Expired value (VND)", Value = Value(expired).ToString("N0", CultureInfo.InvariantCulture), CssClass = "text-danger" });
            r.Kpis.Add(new AiKpi { Label = "Near-expiry units", Value = Num(near.Sum(l => l.QuantityOnHand)), CssClass = "text-warning" });
            r.Kpis.Add(new AiKpi { Label = "Near-expiry value (VND)", Value = Value(near).ToString("N0", CultureInfo.InvariantCulture), CssClass = "text-warning" });

            r.Columns = new() { "Facility", "Product", "Batch", "Expiry Date", "Days Left", "On Hand", "Status" };
            foreach (var l in lots.Take(30))
            {
                var days = l.Batch!.ExpiryDate.DayNumber - today.DayNumber;
                var isExpired = days < 0;
                r.Rows.Add(new()
                {
                    C($"{l.Facility!.Code} — {l.Facility.Name}"),
                    C($"{l.Batch.Product?.Code} — {l.Batch.Product?.Name}"),
                    C(l.Batch.BatchNumber, $"/StockLots/Details/{l.Id}"),
                    C(l.Batch.ExpiryDate.ToString("yyyy-MM-dd")),
                    C(days.ToString(CultureInfo.InvariantCulture), end: true, hi: isExpired),
                    C(Num(l.QuantityOnHand), end: true),
                    C(isExpired ? "Expired" : "Near Expiry", badge: isExpired ? "bg-danger" : "bg-warning text-dark")
                });
            }

            r.Actions.Add(new AiAction { Label = "Open Stock Lots", Url = "/StockLots/Index" });
            if (expired.Count > 0 && !_currentUser.IsAccountant)
                r.Actions.Add(new AiAction { Label = "Create Disposal Issue", Url = "/Issues/Create" });
        }

        // ---------- 3. Surplus ----------

        private async Task BuildSurplusAsync(AiQueryResult r, Entities e)
        {
            var data = await LoadAnalyticsAsync(e);
            var items = data
                .Where(a => a.AvailableStock > a.MinStock)
                .Select(a => (A: a, Surplus: a.AvailableStock - a.MinStock))
                .OrderByDescending(x => x.Surplus)
                .ToList();

            if (items.Count == 0)
            {
                r.Summary = "No facility currently holds stock above its minimum level for this selection, so there is no safe transferable surplus.";
                return;
            }

            var shown = e.Products.Count > 0 ? items : items.Take(15).ToList();
            var total = items.Sum(x => x.Surplus);
            var top = items[0];
            r.Summary = $"{items.Count} facility/product position(s) hold stock above their minimum — {Num(total)} units safely transferable in total. " +
                        $"Largest source: {top.A.FacilityName} with {Num(top.Surplus)} {top.A.Unit} of {top.A.ProductName}.";

            r.Kpis.Add(new AiKpi { Label = "Sources", Value = Num(items.Count) });
            r.Kpis.Add(new AiKpi { Label = "Safe transferable units", Value = Num(total), CssClass = "text-success" });

            r.Columns = new() { "Facility", "Product", "Available", "Min Stock", "Safe Transferable Surplus", "Status" };
            foreach (var (a, surplus) in shown.Take(25))
            {
                r.Rows.Add(new()
                {
                    C($"{a.FacilityCode} — {a.FacilityName}"),
                    C($"{a.ProductCode} — {a.ProductName}"),
                    C(Num(a.AvailableStock), end: true),
                    C(Num(a.MinStock), end: true),
                    C(Num(surplus), end: true, hi: true),
                    C(StatusLabel(a.Status), badge: StatusBadge(a.Status))
                });
            }

            if (_currentUser.IsSupplyChainManager)
                r.Actions.Add(new AiAction { Label = "Open Coordination Hub", Url = "/Coordination/Index" });
            else if (_currentUser.IsFacilityManager)
                r.Actions.Add(new AiAction { Label = "Create Transfer", Url = "/Transfers/Create" });
        }

        // ---------- 4. Demand surge ----------

        private async Task BuildSurgeAsync(AiQueryResult r, Entities e)
        {
            var data = await LoadAnalyticsAsync(e);
            var surges = data
                .Where(a => a.AvgDailySales3d > a.AvgDailySales7d * 1.2m)
                .OrderByDescending(a => a.AvgDailySales7d > 0 ? a.AvgDailySales3d / a.AvgDailySales7d : a.AvgDailySales3d)
                .ThenByDescending(a => a.AvgDailySales3d)
                .ToList();

            List<FacilityProductAnalyticsDto> rows;
            if (surges.Count > 0)
            {
                rows = surges;
                var t = surges[0];
                r.Summary = $"{surges.Count} item(s) show a 3-day demand surge (3-day average more than 20% above the 7-day baseline). " +
                            $"Biggest spike: {t.ProductName} at {t.FacilityName} — {Dec(t.AvgDailySales3d)}/day over 3 days vs {Dec(t.AvgDailySales7d)}/day over 7 days.";
                r.Kpis.Add(new AiKpi { Label = "Surging items", Value = Num(surges.Count), CssClass = "text-danger" });
            }
            else
            {
                rows = data.OrderByDescending(a => a.EffectiveDailyDemand).Take(10).ToList();
                if (rows.Count == 0)
                {
                    r.Summary = "No sales data was found for this scope.";
                    return;
                }
                r.Summary = "No 3-day demand surge detected right now. Showing the items with the highest effective daily demand instead.";
            }

            r.Columns = new() { "Facility", "Product", "3d Avg / day", "7d Avg / day", "Change", "Effective Demand", "Available", "Status" };
            foreach (var a in rows.Take(20))
            {
                var pct = a.AvgDailySales7d > 0 ? (a.AvgDailySales3d / a.AvgDailySales7d - 1m) * 100m : (a.AvgDailySales3d > 0 ? 100m : 0m);
                var isSurge = a.AvgDailySales3d > a.AvgDailySales7d * 1.2m;
                r.Rows.Add(new()
                {
                    C($"{a.FacilityCode} — {a.FacilityName}"),
                    C($"{a.ProductCode} — {a.ProductName}", CoordinationUrl(a)),
                    C(Dec(a.AvgDailySales3d), end: true, hi: isSurge),
                    C(Dec(a.AvgDailySales7d), end: true),
                    C((pct >= 0 ? "+" : "") + pct.ToString("0", CultureInfo.InvariantCulture) + "%", end: true, hi: isSurge),
                    C(Dec(a.EffectiveDailyDemand), end: true),
                    C(Num(a.AvailableStock), end: true),
                    C(StatusLabel(a.Status), badge: StatusBadge(a.Status))
                });
            }

            var firstShort = rows.FirstOrDefault(a => a.Status <= StockHealthStatus.LowStock);
            if (firstShort != null && CoordinationUrl(firstShort) is { } url)
                r.Actions.Add(new AiAction { Label = "Open in Coordination", Url = url });
        }

        // ---------- 5. Pending workflows ----------

        private async Task BuildPendingAsync(AiQueryResult r)
        {
            int? fid = IsScoped ? _currentUser.FacilityId : null;

            var receipts = _context.StockReceipts.AsNoTracking().Include(x => x.Facility)
                .Where(x => x.Status == DocumentStatus.PendingApproval);
            var issues = _context.StockIssues.AsNoTracking().Include(x => x.Facility)
                .Where(x => x.Status == DocumentStatus.PendingApproval);
            var stocktakes = _context.Stocktakes.AsNoTracking().Include(x => x.Facility)
                .Where(x => x.Status == DocumentStatus.PendingApproval);
            var transfers = _context.TransferOrders.AsNoTracking().Include(x => x.FromFacility).Include(x => x.ToFacility)
                .Where(x => x.Status == TransferOrderStatus.PendingApproval || x.Status == TransferOrderStatus.InTransit);

            if (fid.HasValue)
            {
                receipts = receipts.Where(x => x.FacilityId == fid);
                issues = issues.Where(x => x.FacilityId == fid);
                stocktakes = stocktakes.Where(x => x.FacilityId == fid);
                transfers = transfers.Where(x => x.FromFacilityId == fid || x.ToFacilityId == fid);
            }

            var rc = await receipts.CountAsync();
            var ic = await issues.CountAsync();
            var sc = await stocktakes.CountAsync();
            var tpc = await transfers.CountAsync(x => x.Status == TransferOrderStatus.PendingApproval);
            var tic = await transfers.CountAsync(x => x.Status == TransferOrderStatus.InTransit);

            r.Kpis.Add(new AiKpi { Label = "Receipts pending", Value = Num(rc) });
            r.Kpis.Add(new AiKpi { Label = "Issues pending", Value = Num(ic) });
            r.Kpis.Add(new AiKpi { Label = "Transfers pending", Value = Num(tpc) });
            r.Kpis.Add(new AiKpi { Label = "Transfers in transit", Value = Num(tic), CssClass = "text-primary" });
            r.Kpis.Add(new AiKpi { Label = "Stocktakes pending", Value = Num(sc) });

            var total = rc + ic + sc + tpc + tic;
            if (total == 0)
            {
                r.Summary = "There are no documents awaiting approval and no transfers in transit for this scope.";
                return;
            }

            r.Summary = $"{rc} receipt(s), {ic} issue(s), {sc} stocktake(s) and {tpc} transfer(s) are pending approval; {tic} transfer(s) are currently in transit.";

            var rows = new List<(DateTime At, List<AiCell> Cells)>();
            foreach (var x in await receipts.OrderByDescending(x => x.CreatedAt).Take(5).ToListAsync())
                rows.Add((x.CreatedAt, new() { C("Receipt"), C(x.Code, $"/Receipts/Details/{x.Id}"), C(x.Facility?.Name ?? ""), C("Pending Approval", badge: "bg-warning text-dark"), C(x.CreatedAt.AddHours(7).ToString("yyyy-MM-dd HH:mm")) }));
            foreach (var x in await issues.OrderByDescending(x => x.CreatedAt).Take(5).ToListAsync())
                rows.Add((x.CreatedAt, new() { C("Issue"), C(x.Code, $"/Issues/Details/{x.Id}"), C(x.Facility?.Name ?? ""), C("Pending Approval", badge: "bg-warning text-dark"), C(x.CreatedAt.AddHours(7).ToString("yyyy-MM-dd HH:mm")) }));
            foreach (var x in await stocktakes.OrderByDescending(x => x.CreatedAt).Take(5).ToListAsync())
                rows.Add((x.CreatedAt, new() { C("Stocktake"), C(x.Code, $"/Stocktakes/Details/{x.Id}"), C(x.Facility?.Name ?? ""), C("Pending Approval", badge: "bg-warning text-dark"), C(x.CreatedAt.AddHours(7).ToString("yyyy-MM-dd HH:mm")) }));
            foreach (var x in await transfers.OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync())
            {
                var inTransit = x.Status == TransferOrderStatus.InTransit;
                rows.Add((x.CreatedAt, new()
                {
                    C("Transfer"), C(x.Code, $"/Transfers/Details/{x.Id}"),
                    C($"{x.FromFacility?.Name} → {x.ToFacility?.Name}"),
                    C(inTransit ? "In Transit" : "Pending Approval", badge: inTransit ? "bg-info text-dark" : "bg-warning text-dark"),
                    C(x.CreatedAt.AddHours(7).ToString("yyyy-MM-dd HH:mm"))
                }));
            }

            r.Columns = new() { "Type", "Document", "Facility", "Status", "Created" };
            r.Rows = rows.OrderByDescending(x => x.At).Take(20).Select(x => x.Cells).ToList();

            r.Actions.Add(new AiAction { Label = "Open Transfers", Url = "/Transfers/Index" });
        }

        // ---------- 6. Stock lookup ----------

        private async Task BuildStockLookupAsync(AiQueryResult r, Entities e)
        {
            var data = await LoadAnalyticsAsync(e);
            if (data.Count == 0)
            {
                r.Summary = "No stock positions were found for that selection.";
                return;
            }

            List<FacilityProductAnalyticsDto> rows;
            if (e.Products.Count > 0 || e.Facilities.Count > 0)
            {
                rows = data.OrderBy(a => a.ProductName).ThenBy(a => a.FacilityName).ToList();
            }
            else
            {
                rows = data.OrderBy(a => (int)a.Status).ThenBy(a => a.DaysOfSupply ?? 0m).ToList();
            }

            var avail = data.Sum(a => a.AvailableStock);
            var reserved = data.Sum(a => a.ReservedStock);
            var expired = data.Sum(a => a.ExpiredStock);

            var subject = e.Products.Count > 0
                ? (e.Products.Count == 1 ? e.Products[0].Name : $"{e.Products.Count} matching products")
                : "all products";
            r.Summary = $"Live stock for {subject}: {Num(avail)} units available, {Num(reserved)} reserved and {Num(expired)} expired across {data.Select(a => a.FacilityId).Distinct().Count()} facility(ies)." +
                        (e.Products.Count == 0 ? " Showing the most at-risk positions first." : "");

            r.Kpis.Add(new AiKpi { Label = "Available", Value = Num(avail), CssClass = "text-success" });
            r.Kpis.Add(new AiKpi { Label = "Reserved", Value = Num(reserved) });
            r.Kpis.Add(new AiKpi { Label = "Expired", Value = Num(expired), CssClass = expired > 0 ? "text-danger" : "" });

            r.Columns = new() { "Facility", "Product", "Available", "Reserved", "Expired", "Days of Supply", "Status" };
            foreach (var a in rows.Take(30))
            {
                r.Rows.Add(new()
                {
                    C($"{a.FacilityCode} — {a.FacilityName}"),
                    C($"{a.ProductCode} — {a.ProductName}"),
                    C($"{Num(a.AvailableStock)} {a.Unit}", end: true),
                    C(Num(a.ReservedStock), end: true),
                    C(Num(a.ExpiredStock), end: true, hi: a.ExpiredStock > 0),
                    C(Dos(a.DaysOfSupply), end: true),
                    C(StatusLabel(a.Status), badge: StatusBadge(a.Status))
                });
            }

            r.Actions.Add(new AiAction { Label = "Open Stock Lots", Url = "/StockLots/Index" });
        }

        // ---------- 7. Help ----------

        private void BuildHelp(AiQueryResult r)
        {
            r.IsSuccess = false;
            r.ErrorMessage = "Unrecognized intent";
            r.Summary = "I couldn't work out what you're asking. I can answer questions about stock shortages, expiring batches, surplus and transfers, " +
                        "demand surges, pending documents, and live stock levels. Try one of the examples below.";
            r.Suggestions = new()
            {
                "Which products are critically low or out of stock?",
                "Check Hao Hao Instant Noodles stock across all facilities",
                "Which items have a 3-day demand surge right now?",
                "Show all expired and near-expiry batches",
                "Which facilities have surplus instant noodles to transfer?",
                "What documents are pending approval or in transit?"
            };
        }
    }
}
