using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>Thông báo trong app (chuông ở thanh trên). Kind: alert | order | ai | breaker | system.</summary>
public class NotificationService(AppDbContext db)
{
    /// <summary>Thêm vào DbContext (người gọi tự SaveChanges cùng các thay đổi khác).</summary>
    public void Add(int userId, string kind, string title, string? body = null, string? link = null) =>
        db.Notifications.Add(new Notification
        {
            UserId = userId, Kind = kind, Title = Trim(title, 200), Body = body is null ? null : Trim(body, 1000), Link = link,
        });

    public async Task AddAsync(int userId, string kind, string title, string? body = null, string? link = null, CancellationToken ct = default)
    {
        Add(userId, kind, title, body, link);
        await db.SaveChangesAsync(ct);
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}
