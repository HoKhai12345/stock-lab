namespace StockAI.Api.Services.Ai;

/// <summary>Vai trò của AI theo thời điểm trong ngày giao dịch: mỗi lượt AI suy nghĩ khác nhau.</summary>
public record SessionPhase(string Id, string Name, string Instruction, bool CanTrade)
{
    public static SessionPhase At(DateTime utc)
    {
        var vn = PriceRules.ToVn(utc);
        if (!PriceRules.IsTradingDay(DateOnly.FromDateTime(vn)))
            return new("holiday", "Ngày nghỉ",
                "Thị trường nghỉ. Rà soát danh mục và luận điểm, chuẩn bị kế hoạch cho phiên tới. Không đặt lệnh được.", false);
        var t = TimeOnly.FromDateTime(vn);
        return t switch
        {
            _ when t < new TimeOnly(9, 0) => new("premarket", "Trước phiên",
                "TRƯỚC PHIÊN: đọc tin qua đêm, rà soát từng vị thế (luận điểm còn đúng không, điểm cắt lỗ/mục tiêu), " +
                "rồi viết dayPlan: mã muốn mua/bán hôm nay, vùng giá chấp nhận, điều kiện huỷ kế hoạch. " +
                "Lệnh chưa khớp được; targets là danh mục bạn muốn có sau phiên sáng.", false),
            _ when t < new TimeOnly(10, 0) => new("opening", "ATO & đầu phiên sáng",
                "ĐẦU PHIÊN: thực hiện kế hoạch ngày (todayPlan). Giá đầu phiên dao động mạnh: tránh mua đuổi mã đã tăng gần trần, " +
                "ưu tiên mã đúng kế hoạch và đang giữ được nhịp.", true),
            _ when t < new TimeOnly(11, 30) => new("morning", "Giữa phiên sáng",
                "GIỮA PHIÊN SÁNG: theo dõi diễn biến so với kế hoạch; chỉ hành động khi có tín hiệu rõ (tin mới, phá vỡ hỗ trợ/kháng cự, khối lượng đột biến).", true),
            _ when t < new TimeOnly(13, 0) => new("lunch", "Nghỉ trưa",
                "NGHỈ TRƯA: đánh giá phiên sáng, chuẩn bị cho phiên chiều. Lệnh không khớp trong giờ nghỉ.", false),
            _ when t < new TimeOnly(14, 15) => new("afternoon", "Đầu phiên chiều",
                "PHIÊN CHIỀU: đánh giá lại kế hoạch sau phiên sáng, điều chỉnh nếu thị trường đổi hướng. " +
                "Lưu ý cổ phiếu mua ngày T-2 đã về từ 13:00 và có thể bán.", true),
            _ when t < new TimeOnly(14, 45) => new("closing", "Trước ATC",
                "TRƯỚC ATC: quyết định giữ hay bán qua đêm. Cân nhắc rủi ro qua đêm, tin sắp ra; " +
                "nhớ rằng mua lúc này phải giữ tối thiểu tới chiều T+2.", true),
            _ => new("postmarket", "Sau phiên",
                "SAU PHIÊN: tổng kết ngày trong marketView (đúng/sai so với kế hoạch, vì sao), " +
                "viết bài học cho các vị thế vừa đóng (lessons), cập nhật luận điểm/cắt lỗ/mục tiêu cho vị thế đang giữ. Không đặt lệnh được.", false),
        };
    }

    public static string NameOf(string id) => id switch
    {
        "premarket" => "Trước phiên",
        "opening" => "ATO & đầu phiên sáng",
        "morning" => "Giữa phiên sáng",
        "lunch" => "Nghỉ trưa",
        "afternoon" => "Đầu phiên chiều",
        "closing" => "Trước ATC",
        "postmarket" => "Sau phiên",
        "holiday" => "Ngày nghỉ",
        _ => "",
    };
}
