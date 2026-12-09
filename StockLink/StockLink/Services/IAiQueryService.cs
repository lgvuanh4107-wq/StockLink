using StockLink.ViewModels;

namespace StockLink.Services
{
    public interface IAiQueryService
    {
        /// <summary>
        /// Parses a natural-language inventory question, executes it against live data
        /// (scoped by the current user's role/facility) and returns a structured answer.
        /// </summary>
        Task<AiQueryResult> AskAsync(string question);

        /// <summary>Human-readable scope label for the current user.</summary>
        string GetScopeLabel();
    }
}
