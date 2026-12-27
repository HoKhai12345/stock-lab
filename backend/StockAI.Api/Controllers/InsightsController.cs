using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockAI.Api.Services;

namespace StockAI.Api.Controllers;

/// <summary>Tổng quan thị trường: biểu đồ nhiệt theo ngành, phân bổ biến động, khuyến nghị kỹ thuật.</summary>
[ApiController]
[Route("api/market")]
[Authorize]
public class InsightsController(MarketOverviewService overview) : ControllerBase
{
    /// <param name="period">1D | 1W | 1M | 3M | 6M</param>
    [HttpGet("overview")]
    public Task<OverviewDto> Overview([FromQuery] string period = "1D", CancellationToken ct = default) => overview.OverviewAsync(period, ct);

    [HttpGet("recommendations")]
    public Task<List<RecommendationDto>> Recommendations(CancellationToken ct) => overview.RecommendationsAsync(ct);
}
