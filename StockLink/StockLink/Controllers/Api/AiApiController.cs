using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockLink.Data;
using StockLink.Helpers;
using StockLink.Models;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers.Api
{
    [ApiController]
    [Route("api/ai")]
    [Authorize]
    public class AiApiController : ControllerBase
    {
        private static readonly string[] CoordinationKeywords =
        {
            "shortage",
            "transfer",
            "surplus",
            "noodle",
            "ndl-001",
            "thai nguyen",
            "coordination"
        };

        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IAiQueryService _aiService;

        public AiApiController(
            AppDbContext context,
            ICurrentUserService currentUser,
            IAiQueryService aiService)
        {
            _context = context;
            _currentUser = currentUser;
            _aiService = aiService;
        }

        [HttpPost("ask")]
        [ProducesResponseType(typeof(AiAskResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Ask([FromBody] AiAskRequest request)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            if (!_currentUser.IsChainWideRole && !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var question = (request.Question ?? string.Empty).Trim();
            if (question.Length == 0)
            {
                return BadRequest(new { error = "Question is required." });
            }

            if (question.Length > 500)
            {
                question = question[..500];
            }

            AiQueryResult result;
            try
            {
                result = await _aiService.AskAsync(question);
            }
            catch (Exception ex)
            {
                result = new AiQueryResult
                {
                    Question = question,
                    Category = AiQueryCategories.HelpFallback,
                    IsSuccess = false,
                    ErrorMessage = ex.Message,
                    ScopeLabel = _aiService.GetScopeLabel(),
                    Summary = "Sorry, something went wrong while answering that question. Please try again."
                };
            }

            var timestampUtc = DateTime.UtcNow;

            _context.AiQueryLogs.Add(new AiQueryLog
            {
                UserId = _currentUser.UserId!,
                Question = question,
                QueryCategory = result.Category,
                IsSuccess = result.IsSuccess,
                ErrorMessage = result.ErrorMessage is { Length: > 0 } m ? (m.Length > 500 ? m[..500] : m) : null,
                CreatedAt = timestampUtc
            });
            await _context.SaveChangesAsync();

            var summaryMarkdown = result.Summary ?? string.Empty;
            var summaryHtml = SafeMarkdown.Render(summaryMarkdown).ToString() ?? string.Empty;

            var response = new AiAskResponse
            {
                Question = question,
                Category = result.Category,
                IsSuccess = result.IsSuccess,
                ScopeLabel = result.ScopeLabel,
                SummaryMarkdown = summaryMarkdown,
                SummaryHtml = summaryHtml,
                TimestampUtc = timestampUtc
            };

            if (_currentUser.IsSupplyChainManager && MentionsCoordination(question, summaryMarkdown))
            {
                response.SuggestedActionLabel = "Open Supply Chain Coordination";
                response.SuggestedActionUrl = "/Coordination";
            }

            return Ok(response);
        }

        private static bool MentionsCoordination(string question, string summary)
        {
            var combined = $"{question}\n{summary}";
            var folded = FoldDiacritics(combined);

            foreach (var keyword in CoordinationKeywords)
            {
                if (combined.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    folded.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FoldDiacritics(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            var decomposed = input.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (var ch in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString().Normalize(NormalizationForm.FormC);
        }
    }

    public class AiAskRequest
    {
        [Required, StringLength(500)]
        public string Question { get; set; } = string.Empty;
    }

    public class AiAskResponse
    {
        public string Question { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public bool IsSuccess { get; set; }
        public string ScopeLabel { get; set; } = string.Empty;
        public string SummaryMarkdown { get; set; } = string.Empty;
        public string SummaryHtml { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; }
        public string? SuggestedActionLabel { get; set; }
        public string? SuggestedActionUrl { get; set; }
    }
}
