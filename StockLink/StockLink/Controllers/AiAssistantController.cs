using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockLink.Data;
using StockLink.Models;
using StockLink.Services;
using StockLink.ViewModels;

namespace StockLink.Controllers
{
    [Authorize]
    public class AiAssistantController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IAiQueryService _aiService;

        public AiAssistantController(AppDbContext context, ICurrentUserService currentUser, IAiQueryService aiService)
        {
            _context = context;
            _currentUser = currentUser;
            _aiService = aiService;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? q)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return Forbid();
            }

            if (!_currentUser.IsChainWideRole && !_currentUser.FacilityId.HasValue)
            {
                return Forbid();
            }

            var vm = new AiAssistantViewModel
            {
                RoleLabel = _currentUser.Role,
                ScopeLabel = _aiService.GetScopeLabel(),
                IsScoped = !_currentUser.IsChainWideRole,
                Question = q,
                SampleQuestions = new()
                {
                    "Which products are critically low or out of stock?",
                    "Check Hao Hao Instant Noodles stock across all facilities",
                    "Which items have a 3-day demand surge right now?",
                    "Show all expired and near-expiry batches",
                    "Which facilities have surplus instant noodles to transfer?",
                    "What documents are pending approval or in transit?"
                }
            };

            if (!string.IsNullOrWhiteSpace(q))
            {
                var question = q.Trim();
                if (question.Length > 500) question = question[..500];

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

                _context.AiQueryLogs.Add(new AiQueryLog
                {
                    UserId = _currentUser.UserId!,
                    Question = question,
                    QueryCategory = result.Category,
                    IsSuccess = result.IsSuccess,
                    ErrorMessage = result.ErrorMessage is { Length: > 0 } m ? (m.Length > 500 ? m[..500] : m) : null,
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();

                vm.Result = result;
                vm.Question = question;
            }

            vm.History = await _context.AiQueryLogs
                .AsNoTracking()
                .Where(l => l.UserId == _currentUser.UserId)
                .OrderByDescending(l => l.CreatedAt)
                .ThenByDescending(l => l.Id)
                .Take(8)
                .Select(l => new AiHistoryItem
                {
                    Question = l.Question,
                    Category = l.QueryCategory,
                    IsSuccess = l.IsSuccess,
                    CreatedAt = l.CreatedAt
                })
                .ToListAsync();

            return View(vm);
        }
    }
}
