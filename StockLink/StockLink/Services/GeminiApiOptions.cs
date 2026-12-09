namespace StockLink.Services
{
    /// <summary>
    /// Bound from the "GeminiApi" configuration section. An empty ApiKey means the
    /// Gemini engine is disabled and the deterministic offline engine is used.
    /// </summary>
    public class GeminiApiOptions
    {
        public const string SectionName = "GeminiApi";

        public string ApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gemini-4-hydrogen";
        public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/models";

        public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
    }
}
