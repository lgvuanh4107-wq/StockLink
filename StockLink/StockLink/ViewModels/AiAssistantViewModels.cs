namespace StockLink.ViewModels
{
    public static class AiQueryCategories
    {
        public const string ShortageAlerts = "ShortageAlerts";
        public const string ExpiryAlerts = "ExpiryAlerts";
        public const string SurplusAndTransfers = "SurplusAndTransfers";
        public const string DemandSurge = "DemandSurge";
        public const string PendingWorkflows = "PendingWorkflows";
        public const string StockLookup = "StockLookup";
        public const string HelpFallback = "HelpFallback";
        public const string GroundedRag = "GroundedRAG";
    }

    public class AiCell
    {
        public string Text { get; set; } = string.Empty;
        public string? Url { get; set; }
        /// <summary>Optional Bootstrap badge class (e.g. "bg-danger").</summary>
        public string? BadgeClass { get; set; }
        public bool Highlight { get; set; }
        public bool AlignEnd { get; set; }
    }

    public class AiKpi
    {
        public string Label { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string CssClass { get; set; } = string.Empty;
    }

    public class AiAction
    {
        public string Label { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
    }

    public class AiQueryResult
    {
        public string Question { get; set; } = string.Empty;
        public string Category { get; set; } = AiQueryCategories.HelpFallback;
        public bool IsSuccess { get; set; } = true;
        public string? ErrorMessage { get; set; }
        public string ScopeLabel { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string? MatchedEntities { get; set; }
        /// <summary>Which engine produced this answer (Gemini RAG or local analytics).</summary>
        public string EngineSource { get; set; } = string.Empty;
        /// <summary>True when Summary is Markdown-ish text to be rendered via the safe renderer.</summary>
        public bool IsRichText { get; set; }
        public List<AiKpi> Kpis { get; set; } = new();
        public List<string> Columns { get; set; } = new();
        public List<List<AiCell>> Rows { get; set; } = new();
        public List<AiAction> Actions { get; set; } = new();
        public List<string> Suggestions { get; set; } = new();
    }

    public class AiHistoryItem
    {
        public string Question { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public bool IsSuccess { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AiAssistantViewModel
    {
        public string? Question { get; set; }
        public AiQueryResult? Result { get; set; }
        public string RoleLabel { get; set; } = string.Empty;
        public string ScopeLabel { get; set; } = string.Empty;
        public bool IsScoped { get; set; }
        public List<string> SampleQuestions { get; set; } = new();
        public List<AiHistoryItem> History { get; set; } = new();
    }
}
