# Hướng dẫn kiểm tra các chức năng mới

StockAI đang chạy sẵn ở **chế độ thật** (đúng giờ giao dịch HOSE), có watchdog tự khởi động lại khi lỗi.

- Web: http://localhost:4200. Đăng nhập tài khoản `demo` như mọi khi.
- Backend: http://localhost:5193/api/health
- Log: `C:\Project\StockAI\logs\api.log` và `web.log`

> Hôm nay (13/12) là **thứ Bảy**. Lệnh thị trường sẽ bị từ chối "Ngoài giờ giao dịch", đó là đúng luật.
> Lệnh LO/ATO/ATC đặt hôm nay sẽ chờ tới **phiên thứ Hai 14/12**.
> Muốn thấy lệnh khớp ngay thì dùng **chế độ thử** ở mục 8.

Menu bên trái có thêm 3 mục: **🧾 Sổ lệnh & cảnh báo**, **🧪 Backtest**, **🩺 Tình trạng hệ thống**. Góc trên bên phải có thêm chuông **🔔**.

---

## 1. Tình trạng hệ thống (nên xem đầu tiên)
1. Bấm menu **🩺 Tình trạng hệ thống**.
2. Kết quả mong đợi:
   - Dòng trên cùng là "✅ Mọi thứ đang chạy bình thường".
   - Các mục DB, Bảng giá, Tin tức và 6 tiến trình nền đều ✅ (vừa khởi động có thể ghi "Đang khởi động" khoảng 1 phút).
   - Bảng **AI của bạn**: Gemini và Heuristic "Sẵn sàng", tự chơi "Bật", **Lượt kế tiếp 08:45 14/12**. ChatGPT "Tắt" vì chưa có key.
3. Trang tự làm mới mỗi 10 giây. Nếu backend sập, trang báo đỏ "Không kết nối được backend".

## 2. Lệnh chờ LO / ATO / ATC
1. Vào **Bảng giá**, bấm một mã (ví dụ FPT).
2. Ô **Đặt lệnh** có 4 loại: **Thị trường | LO | ATO | ATC**. Dòng mô tả dưới nút giải thích từng loại.
3. Chọn **LO**:
   - Ô giá tự điền giá hiện tại. Nút − / + nhảy đúng bước giá HOSE (10đ / 50đ / 100đ). Nhãn ghi rõ sàn – trần.
   - Bấm − vài lần cho giá thấp hơn giá hiện tại, rồi bấm **Mua LO 100 FPT**.
   - Mong đợi: "Đã đặt lệnh LO MUA 100 FPT giá … — chờ khớp phiên 14/12, giữ …đ".
   - Dòng **Đang giữ cho lệnh chờ** xuất hiện, **Sức mua** giảm đúng số tiền giữ.
   - Lệnh hiện trong **Lệnh chờ khớp FPT** ngay dưới nút.
4. Thử nhập giá sai để xem thông báo từ chối:
   - Giá lẻ bước (ví dụ 47.610): "sai bước giá".
   - Giá vượt trần: "ngoài biên độ ±7%".
5. Chọn **ATO** hoặc **ATC**, đặt mua 100. Lệnh mua giữ tiền theo **giá trần** (giống công ty chứng khoán thật).
6. Bấm **✕** cạnh một lệnh để huỷ. Tiền giữ được trả lại sức mua.
7. Mở menu **🧾 Sổ lệnh & cảnh báo** để xem toàn bộ lệnh (tab Đang chờ / Tất cả): trạng thái, giá khớp, lý do bị từ chối.
8. **Thứ Hai 14/12** sẽ diễn ra như sau:
   - 9:15: lệnh ATO khớp. Lệnh LO khớp nếu giá mở cửa đạt giá đặt.
   - Trong phiên: lệnh LO khớp ngay khi giá chạm.
   - 14:45: lệnh ATC khớp, lệnh còn lại hết hạn.
   - Mỗi lần khớp hoặc bị từ chối đều có thông báo ở 🔔.

## 3. Cảnh báo giá + chuông 🔔
1. Ở trang một mã, kéo xuống thẻ **🔔 Cảnh báo giá**.
2. Chọn loại cảnh báo, nhập mức rồi bấm **Thêm cảnh báo**. Các loại:
   - Giá vượt lên trên
   - Giá giảm xuống dưới
   - Tăng trong ngày ≥ %
   - Giảm trong ngày ≥ %
   - Khối lượng ≥ X lần bình quân 20 phiên
3. **Thử nhanh** (trong giờ giao dịch, hoặc ở chế độ thử mục 8): chọn đúng chiều mã đang chạy so với tham chiếu.
   - Ngoài giờ giao dịch cảnh báo **không** kiểm tra, vì giá là số liệu cũ của phiên trước. Cảnh báo đặt cuối tuần sẽ bắt đầu kiểm tra từ 9:00 thứ Hai.
   - Ví dụ FPT đang −1,45%: chọn "Giảm trong ngày ≥ (%)" và nhập 1.
   - Trong khoảng 10–15 giây, chuông 🔔 có số đỏ. Bấm vào sẽ thấy "🔔 FPT giảm -1.45% trong ngày (≥ 1.00%)".
   - Dòng cảnh báo chuyển thành "✅ đã báo … @ giá".
4. Nhập "Giá vượt lên trên" nhỏ hơn giá hiện tại sẽ bị từ chối ngay ("đã ≥ …, chọn mức cao hơn").
5. Trong chuông, bấm một thông báo để mở đúng trang liên quan. Bấm **Đánh dấu đã đọc hết** để xoá số đỏ.
6. Mỗi ngày giao dịch lúc **15:05**, chuông có thêm báo cáo "📒 Chốt sổ phiên dd/MM": % ngày và % luỹ kế của bạn và từng AI.

## 4. Biểu đồ: MA20 / MA50 và điểm mua/bán
1. Trang cổ phiếu, biểu đồ **Đường**, chọn **1 năm**.
2. Bấm **MA20** (đường cam) và **MA50** (đường tím). Bấm lại để tắt.
3. Nút **⇅ Lệnh** (bật sẵn) vẽ mũi tên ▲ mua / ▼ bán của bạn và các AI, mỗi người một màu, kèm tên và khối lượng.
   - Dễ thấy nhất: tài khoản `demo` → mã **FPT** hoặc **MWG**, chọn khung **1 tháng** hoặc **5 ngày**. Gemini đã mua 2 mã này ngày 10/12.

## 5. Cầu dao an toàn cho AI
1. Vào **AI Arena** → chọn Gemini → khung cấu hình có mục mới **⛔ Cầu dao an toàn**. Mặc định:

   | Tuỳ chọn | Mặc định | Khi chạm |
   |---|---|---|
   | Lỗ trong ngày | 5% | Dừng tới 8:00 phiên sau |
   | Giảm từ đỉnh | 20% | Dừng hẳn, chờ bạn bật lại |
   | Số lệnh AI/ngày | 20 | Lệnh **mua** vượt mức bị bỏ qua; lệnh bán (giảm rủi ro) vẫn được đặt |
   | Lỗi liên tiếp | 5 | Dừng tới phiên sau. Lỗi tạm thời (Gemini quá tải 503, rate limit, mạng; hiện với dấu ⏳) **không** tính, hệ thống vẫn tự thử lại |
   | Mỗi lệnh | ≤ 5% KL bình quân 20 phiên | Khối lượng bị giảm xuống mức này |

   Sửa xong bấm Lưu như mọi khi.
2. Khi cầu dao ngắt:
   - Trang **🧭 Quản lý AI** hiện banner đỏ "⛔ Cầu dao an toàn đã ngắt", kèm lý do và nút **▶ Bật lại AI**.
   - Chuông 🔔 có thông báo.
   - Trang 🩺 ghi "Cầu dao ngắt".
   - Các lượt AI trong lúc ngắt **không gọi Gemini** (không tốn quota). Cắt lỗ/chốt lời tự động vẫn chạy.
3. Mình đã thử trên một tài khoản test:
   - Giả lập sụt 50% → cầu dao ngắt đúng, có thông báo, lượt AI bị chặn.
   - Bấm "Bật lại AI" → hết banner.
   - Bình thường bạn sẽ không thấy banner trừ khi AI lỗ thật.

## 6. Backtest
1. Menu **🧪 Backtest**. Chọn số phiên (250 ≈ 1 năm), vốn, "Cân lại danh mục mỗi 5 phiên", rồi bấm **▶ Chạy backtest**. Mất khoảng 1 giây.
2. Kết quả:
   - Lợi nhuận chiến lược so với **rổ chia đều** (mua giữ cả 35 mã)
   - Sụt giảm tối đa, Sharpe
   - Số lệnh, phí, tỷ lệ thắng, số lần cắt lỗ/chốt lời
   - Biểu đồ 2 đường
   - Nhật ký từng lệnh kèm lý do
   - Danh mục cuối kỳ, lãi/lỗ theo mã
3. Thử đổi cấu hình rồi chạy lại để so sánh: số mã, tỷ trọng, cắt lỗ, "cân lại mỗi 1 phiên" và "mỗi 20 phiên".
   - Ví dụ cân lại mỗi ngày → gần 500 lệnh, phí hơn 10 triệu, lỗ nặng hơn. Giao dịch nhiều làm hao vốn rõ rệt.
   - Ô "Lấy cấu hình từ" nạp cấu hình hiện tại của Gemini hoặc Heuristic.
4. Lưu ý: backtest dùng **bộ quy tắc của Heuristic** và không có tin tức quá khứ. Gemini không backtest được.
   - Năm qua rổ 35 mã giảm khoảng 21%, nên kết quả âm là phản ánh thị trường. Đây không phải lỗi.

## 7. AI vẫn tự chơi như trước
- Gemini của `demo` vẫn bật tự chơi theo lịch 08:45 · 09:20 · 13:15 · 14:20 · 15:00 các ngày giao dịch.
- Kiểm tra sau phiên thứ Hai ở **🧭 Quản lý AI → 📜 Nhật ký hoạt động** và **📒 Sổ phiên**.
- Nếu Gemini quá tải (lỗi 503), hệ thống tự thử lại như đã làm trước đây.

## 8. (Tuỳ chọn) Chế độ thử, cho lệnh chờ khớp ngay cuối tuần
Ở chế độ thử, hệ thống bỏ kiểm tra giờ. Lệnh LO khớp khi giá đạt, ATO/ATC khớp ngay, lệnh thị trường đặt được. Mỗi lệnh dùng tiền ảo của `demo`.

Mở PowerShell. Bước 1, tắt bản đang chạy:
```powershell
powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\stop-stockai.ps1
```
Bước 2, chạy backend chế độ thử (để cửa sổ này mở):
```powershell
cd C:\Project\StockAI\backend\StockAI.Api; $env:Trading__EnforceSessionHours='false'; dotnet run --launch-profile http
```
Bước 3, mở cửa sổ PowerShell khác để chạy frontend:
```powershell
cd C:\Project\StockAI\frontend; npm start
```
Bước 4, thử xong thì đóng 2 cửa sổ trên và bật lại chế độ thật:
```powershell
powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\start-stockai.ps1
```

## 9. Bật / tắt / tự chạy cùng Windows
Bật StockAI (chạy ẩn, tự bật Docker/Postgres, tự chạy lại khi lỗi):
```powershell
powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\start-stockai.ps1
```
Tắt StockAI:
```powershell
powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\stop-stockai.ps1
```
**Tự chạy khi đăng nhập Windows** (bạn tự làm một lần):
1. Nhấn `Win + R`, gõ `shell:startup`, Enter.
2. Chuột phải → New → Shortcut, dán vào ô vị trí:
   `powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "C:\Project\StockAI\scripts\start-stockai.ps1"`
3. Đặt tên "StockAI" → Finish.
4. Nhớ tắt chế độ ngủ của máy trong giờ giao dịch (Settings → System → Power) để AI tự chơi được.

> Mình có viết script đăng ký Task Scheduler (`scripts\install-autostart.ps1`), nhưng Windows Defender chặn file này vì giống mẫu "tạo tác vụ chạy PowerShell ẩn".
> Mình không lách Defender, nên dùng cách shortcut ở trên. File đó đang bị Defender khoá, không chạy được. Bạn có thể xoá trong Windows Security → Protection history.

---

### Dữ liệu thử mình đã dọn
- Các tài khoản test (`qa24069`, `hist13708`, `aitest700509`) đã **tắt AI tự chơi** để không tốn quota Gemini.
  - Trước đó 2 tài khoản test cũ vẫn bật Gemini, nên có thể đã dùng thêm một ít quota.
- Lệnh chờ và cảnh báo của các tài khoản test đã huỷ.
- Tài khoản `demo` của bạn **không bị đụng tới**.
