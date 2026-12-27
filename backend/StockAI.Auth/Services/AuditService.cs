using System.Net.Http.Headers;
using StockAI.Auth.Data;

namespace StockAI.Auth.Services;

public class AuditService(AuthDbContext db)
{
    public async Task LogAsync(HttpContext http, AppUser? actor, string action, AppUser? target, string detail, CancellationToken ct)
    {
        db.Audit.Add(new AuditLog
        {
            ActorId = actor?.Id,
            Actor = actor?.Username ?? "",
            Action = action,
            TargetId = target?.Id,
            Target = target?.Username ?? "",
            Detail = detail,
            Ip = http.Request.Headers["X-Real-IP"].FirstOrDefault() ?? http.Connection.RemoteIpAddress?.ToString() ?? "",
        });
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Gọi StockAI.Api xoá dữ liệu nghiệp vụ (danh mục, lệnh, AI, danh mục thật...) của một tài khoản.
/// Chuyển tiếp token của người thao tác: API chính tự kiểm tra lại quyền.
/// </summary>
public class StockApiClient(HttpClient http)
{
    public const string Name = "stock-api";

    public async Task<(bool Ok, string Error)> PurgeUserDataAsync(int userId, string bearer, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"api/admin/users/{userId}/data");
        req.Headers.Authorization = AuthenticationHeaderValue.Parse(bearer);
        try
        {
            using var res = await http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return (true, "");
            var body = await res.Content.ReadAsStringAsync(ct);
            return (false, $"API chính trả {(int)res.StatusCode}: {body}");
        }
        catch (Exception ex)
        {
            return (false, $"Không gọi được API chính: {ex.Message}");
        }
    }
}
