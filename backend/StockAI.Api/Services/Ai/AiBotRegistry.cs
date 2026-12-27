namespace StockAI.Api.Services.Ai;

public class AiBotConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>heuristic | gemini | openai | openai-chat</summary>
    public string Provider { get; set; } = "heuristic";
    public string Model { get; set; } = "";
    public string? BaseUrl { get; set; }
    public bool Enabled { get; set; } = true;
    public string Color { get; set; } = "#a371f7";
}

public record AiBot(AiBotConfig Config, IAiAdvisor? Advisor, string? DisabledReason)
{
    public string Id => Config.Id;
    public string Name => Config.Name;
    public bool IsActive => Advisor is not null;
}

/// <summary>
/// Danh sách đối thủ AI lấy từ cấu hình "Ai:Bots". API key đọc từ "Ai:Keys:{id}" (user-secrets / biến môi trường),
/// không nằm trong appsettings.json. Bot thiếu key vẫn hiển thị nhưng ở trạng thái tắt.
/// </summary>
public class AiBotRegistry
{
    public const string HttpClientName = "llm";
    private readonly Dictionary<string, AiBot> _bots;

    public AiBotRegistry(IConfiguration config, IHttpClientFactory httpFactory, HeuristicAdvisor heuristic)
    {
        var list = config.GetSection("Ai:Bots").Get<List<AiBotConfig>>() ?? [];
        if (list.Count == 0) list.Add(new AiBotConfig { Id = "heuristic", Name = "Heuristic", Provider = "heuristic" });

        _bots = list.ToDictionary(b => b.Id, b => Build(b, config, httpFactory, heuristic), StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<AiBot> All => _bots.Values.ToList();
    public IEnumerable<AiBot> Active => _bots.Values.Where(b => b.IsActive);
    public AiBot? Get(string id) => _bots.GetValueOrDefault(id);

    private static AiBot Build(AiBotConfig b, IConfiguration config, IHttpClientFactory httpFactory, HeuristicAdvisor heuristic)
    {
        if (!b.Enabled) return new AiBot(b, null, "Đã tắt trong cấu hình.");

        var provider = b.Provider.ToLowerInvariant();
        if (provider == "heuristic") return new AiBot(b, heuristic, null);

        var key = config[$"Ai:Keys:{b.Id}"];
        if (string.IsNullOrWhiteSpace(key))
            key = Environment.GetEnvironmentVariable(provider == "gemini" ? "GEMINI_API_KEY" : "OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
            return new AiBot(b, null, $"Chưa có API key (Ai:Keys:{b.Id}).");
        if (string.IsNullOrWhiteSpace(b.Model))
            return new AiBot(b, null, "Chưa cấu hình Model.");

        var http = httpFactory.CreateClient(HttpClientName);
        IAiAdvisor? advisor = provider switch
        {
            "gemini" => new GeminiAdvisor(http, b, key),
            "openai" or "openai-chat" => new OpenAiAdvisor(http, b, key),
            _ => null,
        };
        return advisor is null
            ? new AiBot(b, null, $"Provider '{b.Provider}' không được hỗ trợ.")
            : new AiBot(b, advisor, null);
    }
}
