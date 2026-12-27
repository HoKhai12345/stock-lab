using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services.News;

public record FeedConfig(string Name, string Url);

/// <summary>
/// Định kỳ đọc RSS các báo tài chính, lưu tiêu đề + đoạn tóm tắt do báo cung cấp + link bài gốc.
/// Không sao chép nội dung bài viết; người đọc bấm link để đọc bài đầy đủ tại trang nguồn.
/// </summary>
public partial class RssNewsFeed(IServiceScopeFactory scopes, IHttpClientFactory httpFactory,
    IConfiguration config, ILogger<RssNewsFeed> log) : BackgroundService
{
    public const string HttpClientName = "rss";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var feeds = config.GetSection("News:Feeds").Get<List<FeedConfig>>() ?? [];
        var interval = TimeSpan.FromMinutes(config.GetValue("News:PollMinutes", 10));
        if (feeds.Count == 0) { log.LogWarning("No RSS feeds configured (News:Feeds)"); return; }

        while (!ct.IsCancellationRequested)
        {
            var added = 0;
            foreach (var feed in feeds)
            {
                try { added += await PullAsync(feed, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning("RSS {Feed} failed: {Message}", feed.Name, ex.Message);
                }
            }
            log.LogInformation("RSS poll done: {Added} new articles", added);
            Heartbeat.Beat("news");
            await Task.Delay(interval, ct);
        }
    }

    private async Task<int> PullAsync(FeedConfig feed, CancellationToken ct)
    {
        var http = httpFactory.CreateClient(HttpClientName);
        await using var stream = await http.GetStreamAsync(feed.Url, ct);
        var doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);
        var maxAge = DateTime.UtcNow.AddDays(-config.GetValue("News:MaxAgeDays", 3));

        var items = doc.Descendants("item").Select(i => new
        {
            Title = Clean(i.Element("title")?.Value),
            Url = (i.Element("link")?.Value ?? i.Element("guid")?.Value ?? "").Trim(),
            Summary = Truncate(Clean(i.Element("description")?.Value), 400),
            Published = ParseDate(i.Element("pubDate")?.Value) ?? DateTime.UtcNow,
        })
        .Where(x => x.Title.Length > 0 && x.Url.StartsWith("http") && x.Published >= maxAge)
        .ToList();
        if (items.Count == 0) return 0;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var urls = items.Select(x => x.Url).ToList();
        var known = (await db.News.Where(n => n.Url != null && urls.Contains(n.Url)).Select(n => n.Url!).ToListAsync(ct)).ToHashSet();
        var tagger = new NewsTagger(await db.Stocks.Select(s => s.Symbol).ToListAsync(ct));

        var fresh = items.Where(x => known.Add(x.Url)).Select(x => new NewsArticle
        {
            Title = x.Title,
            Summary = x.Summary,
            Url = x.Url,
            Source = feed.Name,
            PublishedAt = x.Published,
            Symbol = tagger.DetectSymbol(x.Title, x.Summary),
            Sentiment = NewsTagger.Sentiment(x.Title, x.Summary),
        }).ToList();

        db.News.AddRange(fresh);
        await db.SaveChangesAsync(ct);
        return fresh.Count;
    }

    /// <summary>Bỏ thẻ HTML/ảnh, giải mã entity (Vietstock mã hoá 2 lần), gộp khoảng trắng.</summary>
    private static string Clean(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var s = WebUtility.HtmlDecode(WebUtility.HtmlDecode(html));
        s = TagRegex().Replace(s, " ");
        return SpaceRegex().Replace(s, " ").Trim();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";

    /// <summary>RFC-822, chấp nhận năm 2 chữ số (CafeF) và múi giờ dạng +0700.</summary>
    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = OffsetRegex().Replace(value.Trim(), "$1$2:$3");
        string[] formats = ["ddd, dd MMM yyyy HH:mm:ss zzz", "ddd, dd MMM yy HH:mm:ss zzz", "dd MMM yyyy HH:mm:ss zzz", "ddd, d MMM yyyy HH:mm:ss zzz"];
        if (DateTimeOffset.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d))
            return d.UtcDateTime;
        return DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d) ? d.UtcDateTime : null;
    }

    [GeneratedRegex("<[^>]+>")] private static partial Regex TagRegex();
    [GeneratedRegex(@"\s+")] private static partial Regex SpaceRegex();
    [GeneratedRegex(@"([+-])(\d{2})(\d{2})$")] private static partial Regex OffsetRegex();
}
