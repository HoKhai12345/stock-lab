using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace StockAI.Api.Services.Ai;

/// <summary>Google Gemini qua REST generateContent (header x-goog-api-key).</summary>
public class GeminiAdvisor(HttpClient http, AiBotConfig bot, string apiKey) : IAiAdvisor, IAiChat
{
    public async Task<string> ChatAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
    {
        var baseUrl = (bot.BaseUrl ?? "https://generativelanguage.googleapis.com/v1beta").TrimEnd('/');
        var contents = new JsonArray();
        foreach (var t in turns)
            contents.Add(new JsonObject
            {
                ["role"] = t.Role == "assistant" ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = t.Text }),
            });
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
            ["contents"] = contents,
        };
        var json = await LlmHttp.SendAsync(http, () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/models/{Uri.EscapeDataString(bot.Model)}:generateContent")
            {
                Content = JsonContent.Create(body),
            };
            req.Headers.Add("x-goog-api-key", apiKey);
            return req;
        }, "Gemini", ct);
        if (json["promptFeedback"]?["blockReason"]?.GetValue<string>() is { } block)
            throw new AiProviderException($"Gemini chặn yêu cầu: {block}");
        return ExtractText(json);
    }

    private static string ExtractText(JsonNode json)
    {
        var parts = json["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        return string.Concat(parts?
            .Where(p => p?["thought"]?.GetValue<bool>() != true)
            .Select(p => p?["text"]?.GetValue<string>() ?? "") ?? []);
    }

    public async Task<AiPlan> PlanAsync(AiContext context, CancellationToken ct)
    {
        var baseUrl = (bot.BaseUrl ?? "https://generativelanguage.googleapis.com/v1beta").TrimEnd('/');
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = LlmPrompt.System }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = LlmPrompt.User(context) }),
            }),
            ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json" },
        };

        HttpRequestMessage MakeRequest()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/models/{Uri.EscapeDataString(bot.Model)}:generateContent")
            {
                Content = JsonContent.Create(body),
            };
            req.Headers.Add("x-goog-api-key", apiKey);
            return req;
        }

        var json = await LlmHttp.SendAsync(http, MakeRequest, "Gemini", ct);
        if (json["promptFeedback"]?["blockReason"]?.GetValue<string>() is { } block)
            throw new AiProviderException($"Gemini chặn yêu cầu: {block}");

        return LlmPrompt.Parse(ExtractText(json));
    }
}

/// <summary>
/// OpenAI (ChatGPT). Provider "openai" dùng Responses API (/v1/responses);
/// provider "openai-chat" dùng Chat Completions — hợp với các dịch vụ tương thích OpenAI (đổi BaseUrl).
/// </summary>
public class OpenAiAdvisor(HttpClient http, AiBotConfig bot, string apiKey) : IAiAdvisor, IAiChat
{
    public async Task<string> ChatAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
    {
        var baseUrl = (bot.BaseUrl ?? "https://api.openai.com/v1").TrimEnd('/');
        var useChat = bot.Provider.Equals("openai-chat", StringComparison.OrdinalIgnoreCase);
        var messages = new JsonArray();
        if (useChat) messages.Add(new JsonObject { ["role"] = "system", ["content"] = system });
        foreach (var t in turns)
            messages.Add(new JsonObject { ["role"] = t.Role == "assistant" ? "assistant" : "user", ["content"] = t.Text });
        JsonObject body = useChat
            ? new JsonObject { ["model"] = bot.Model, ["messages"] = messages }
            : new JsonObject { ["model"] = bot.Model, ["instructions"] = system, ["input"] = messages };
        var json = await LlmHttp.SendAsync(http, () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/{(useChat ? "chat/completions" : "responses")}")
            {
                Content = JsonContent.Create(body),
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            return req;
        }, bot.Name, ct);
        return ExtractText(json, useChat);
    }

    private string ExtractText(JsonNode json, bool useChat)
    {
        if (useChat) return json["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
        if (json["status"]?.GetValue<string>() is "incomplete")
            throw new AiProviderException($"{bot.Name} trả lời chưa xong: {json["incomplete_details"]?["reason"]}");
        return string.Concat((json["output"]?.AsArray() ?? [])
            .Where(o => o?["type"]?.GetValue<string>() == "message")
            .SelectMany(o => o?["content"]?.AsArray() ?? [])
            .Where(c => c?["type"]?.GetValue<string>() == "output_text")
            .Select(c => c?["text"]?.GetValue<string>() ?? ""));
    }

    public async Task<AiPlan> PlanAsync(AiContext context, CancellationToken ct)
    {
        var baseUrl = (bot.BaseUrl ?? "https://api.openai.com/v1").TrimEnd('/');
        var useChat = bot.Provider.Equals("openai-chat", StringComparison.OrdinalIgnoreCase);

        JsonObject body = useChat
            ? new JsonObject
            {
                ["model"] = bot.Model,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = LlmPrompt.System },
                    new JsonObject { ["role"] = "user", ["content"] = LlmPrompt.User(context) }),
                ["response_format"] = new JsonObject { ["type"] = "json_object" },
            }
            : new JsonObject
            {
                ["model"] = bot.Model,
                ["instructions"] = LlmPrompt.System,
                ["input"] = LlmPrompt.User(context),
                ["text"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_object" } },
            };

        HttpRequestMessage MakeRequest()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/{(useChat ? "chat/completions" : "responses")}")
            {
                Content = JsonContent.Create(body),
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            return req;
        }

        var json = await LlmHttp.SendAsync(http, MakeRequest, bot.Name, ct);

        var text = ExtractText(json, useChat);
        return LlmPrompt.Parse(text);
    }
}

internal static class LlmHttp
{
    /// <summary>Chờ trước mỗi lần thử lại khi nhà cung cấp lỗi tạm thời (quá tải 503, 429, 5xx, timeout, mất mạng).</summary>
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    /// <summary>
    /// Gửi request (tự thử lại tối đa 3 lần khi lỗi tạm thời), đổi lỗi HTTP thành thông báo dễ hiểu (không bao giờ chứa API key).
    /// Nhận hàm tạo request vì một HttpRequestMessage chỉ gửi được một lần.
    /// </summary>
    public static async Task<JsonNode> SendAsync(HttpClient http, Func<HttpRequestMessage> makeRequest, string provider, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await SendOnceAsync(http, makeRequest, provider, ct); }
            catch (AiProviderException ex) when (ex.Transient && attempt < RetryDelays.Length)
            {
                await Task.Delay(RetryDelays[attempt], ct);
            }
        }
    }

    private static async Task<JsonNode> SendOnceAsync(HttpClient http, Func<HttpRequestMessage> makeRequest, string provider, CancellationToken ct)
    {
        using var req = makeRequest();
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, ct); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiProviderException($"{provider} không phản hồi (timeout).") { Transient = true };
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderException($"Không kết nối được {provider}: {ex.Message}") { Transient = true };
        }

        using (res)
        {
            var raw = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                string? detail = null;
                try { detail = JsonNode.Parse(raw)?["error"]?["message"]?.GetValue<string>(); } catch { /* không phải JSON */ }
                detail ??= raw.Length > 300 ? raw[..300] : raw;
                var hint = res.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "API key sai hoặc không có quyền. ",
                    HttpStatusCode.TooManyRequests => "Hết hạn mức (rate limit / quota). ",
                    HttpStatusCode.NotFound => "Không tìm thấy model hoặc endpoint — kiểm tra tên model trong cấu hình. ",
                    _ => "",
                };
                var code = (int)res.StatusCode;
                throw new AiProviderException($"{provider} lỗi {code}: {hint}{detail}") { Transient = code == 429 || code >= 500 };
            }
            return JsonNode.Parse(raw) ?? throw new AiProviderException($"{provider} trả về rỗng.");
        }
    }
}
