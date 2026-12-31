# StockAI — Xem chứng khoán, giao dịch demo & thi đấu với AI

| Thành phần | Công nghệ |
|---|---|
| Frontend | Angular 18 (standalone, signals), lightweight-charts |
| Backend | ASP.NET Core 9 Web API, EF Core, JWT, BCrypt |
| Database | PostgreSQL 16 (Docker, cổng **5433**) |
| AI | Nhiều đối thủ: **Gemini**, **ChatGPT** (gọi REST, key do bạn tự điền) + **Heuristic** (không cần key) |

## Tính năng
- **Tài khoản**: đăng ký / đăng nhập (JWT). Mỗi tài khoản có danh mục 100.000.000đ tiền ảo của **bạn**, và mỗi AI có một danh mục riêng cũng 100tr.
- **Bảng giá** kiểu bảng điện VN: trần/sàn/tham chiếu, màu tím/xanh lơ/vàng, nháy giá, lọc ngành, danh sách theo dõi.
- **Chi tiết mã**: biểu đồ nến + khối lượng, đặt lệnh mua/bán (lô 100, phí 0.15%, thuế bán 0.1%), tin liên quan.
- **Danh mục**: tài sản, sức mua, tiền chờ về, cổ phiếu khả dụng / chờ về T+2, lịch sử lệnh, nút chơi lại.
- **Tin tức thật** từ RSS CafeF, Vietstock, VnExpress (10 phút/lần, giữ tin 3 ngày gần nhất): lưu tiêu đề, đoạn tóm tắt của báo và link bài gốc. Bài được tự gắn mã cổ phiếu (theo mã/tên công ty) và chấm sắc thái tích cực/tiêu cực theo từ khoá. Danh sách nguồn ở `News:Feeds`.
- **AI Arena** (module đặc biệt):
  - Mỗi AI đọc tin tức gần đây + bảng giá → **tổng hợp tin**, **nhận định thị trường**, đặt **danh mục mục tiêu** (kèm lý do, độ tin cậy) rồi tự khớp lệnh.
  - Chạy theo lịch từng phiên hoặc bấm “Chơi ngay”. Mỗi AI có cấu hình riêng (xem bên dưới).
  - **So sánh Bạn vs các AI**: xếp hạng, lợi nhuận %, lãi đã chốt, tỉ lệ thắng, drawdown tối đa, đường lợi nhuận của tất cả trên một biểu đồ.

## Nguồn dữ liệu giá (`Market:Source`)
- **`real`** (mặc định): `RealMarketFeed`
  - Bảng giá realtime từ **VPS** (`bgapidatafeed.vps.com.vn`): 5 giây/lần trong giờ giao dịch (9:00–11:30, 13:00–14:45), 60 giây/lần ngoài giờ.
  - Nến ngày từ **DNSE** (`services.entrade.com.vn`): đồng bộ 400 ngày lúc khởi động và mỗi chiều sau 15h.
  - Rổ mã: VN30 + DGC, PNJ, POW, REE, VND (sửa trong `Data/Seed.cs`).
- **`sim`**: `MarketSimulator` + `NewsGenerator`, giá và tin giả chạy 24/7. Dùng khi không có mạng hoặc khi nguồn thật bị lỗi.

> ⚠️ VPS/DNSE là API công khai **không chính thức**: có thể đổi định dạng hoặc chặn bất kỳ lúc nào, và không có cam kết về độ trễ. Chỉ nên dùng cho học tập/demo. Sản phẩm thật cần hợp đồng dữ liệu (SSI FastConnect, VNDirect, FiinTrade...).
> Giờ giao dịch chưa tính ngày lễ. Lệnh trong app là lệnh ảo, khớp ngay theo giá mới nhất kể cả ngoài giờ.

## Nghiệp vụ giao dịch (mô phỏng HOSE, mục `Trading`)
- Lệnh khớp ngay theo giá thị trường hiện tại, **chỉ trong giờ giao dịch** 9:00–11:30, 13:00–14:45 thứ 2–6, trừ ngày lễ (`Trading:Holidays`, tự thêm ngày nghỉ hằng năm).
- Lô 100, tối đa 500.000 cp/lệnh. Phí 0,15% hai chiều, thuế bán 0,1%.
- **Thanh toán T+2** (`SettlementDays`, `SettlementTime`):
  - Mua ngày T → cổ phiếu về tài khoản 13:00 ngày giao dịch T+2 mới bán được. Không mua-bán trong ngày.
  - Bán ngày T → tiền về 13:00 T+2 mới dùng để mua được (không ứng trước). Giao diện hiển thị Sức mua, Tiền bán chờ về, KL khả dụng và KL chờ về.
- `EnforceSessionHours: false` cho phép khớp lệnh ngoài giờ (chỉ để test).

## Cấu hình cách AI chơi (từng AI, từng người dùng — AI Arena → ⚙️)
| Mục | Ý nghĩa |
|---|---|
| Tự động + Lịch chạy | Các mốc giờ trong phiên (mặc định 09:20 và 13:15). Mỗi mốc AI đọc tin, nhận định phiên, đặt lệnh 1 lần |
| Khẩu vị rủi ro | Mẫu Thận trọng / Cân bằng / Mạo hiểm, hoặc tự chỉnh từng thông số |
| Tỉ trọng tối đa/mã, Số mã tối đa, Tiền mặt tối thiểu | Giới hạn hệ thống áp lên danh mục AI đề xuất |
| Cắt lỗ / Chốt lời (%) | Hệ thống tự kiểm tra mỗi phút trong phiên, bán phần đã về (không gọi AI) |
| Phạm vi mã | Toàn bộ rổ, danh sách theo dõi, hoặc tự chọn mã. Mã đang giữ ngoài phạm vi sẽ bị bán dần |
| Phong cách, Chỉ dẫn thêm | Gửi kèm prompt để AI chơi theo ý bạn |

Mỗi lượt AI nhận: phiên và **vai trò** của lượt, quy tắc trên, danh mục của chính nó (CP đã về/chờ về, sức mua, luận điểm và điểm cắt lỗ/mục tiêu của từng vị thế), **trí nhớ** (kế hoạch hôm nay, nhận định lượt trước, vị thế vừa đóng, 10 bài học gần nhất), bảng giá kèm **chỉ báo kỹ thuật** (MA20/50, RSI14, MACD, KL so với TB 20 phiên, khoảng cách đỉnh/đáy 60 phiên) và tin tức.

### AI tự chơi theo phiên (lịch mặc định)
| Giờ | Vai trò | AI làm gì |
|---|---|---|
| 08:45 | Trước phiên | Đọc tin qua đêm, rà soát vị thế, viết kế hoạch ngày (chưa đặt lệnh) |
| 09:20 | ATO & đầu phiên | Thực hiện kế hoạch, tránh mua đuổi |
| 13:15 | Phiên chiều | Đánh giá lại, CP mua T-2 đã về có thể bán |
| 14:20 | Trước ATC | Quyết định giữ hay bán qua đêm |
| 15:00 | Sau phiên | Tổng kết ngày, viết bài học cho vị thế vừa đóng, cập nhật luận điểm/cắt lỗ/mục tiêu |

- Mỗi vị thế AI đặt **luận điểm + giá cắt lỗ + giá mục tiêu + số phiên dự kiến giữ**. Hệ thống tự bán phần đã về khi giá chạm các mức này (kiểm tra mỗi phút trong phiên).
- Nhật ký (kế hoạch, tổng kết, bài học) xem trong AI Arena và được gửi lại cho AI ở các lượt sau.

## Sổ phiên giao dịch (menu 📒 Sổ phiên)
- Mỗi ngày giao dịch, lúc `Trading:DayCloseTime` (mặc định 15:05), hệ thống **chốt sổ** cho mọi danh mục (bạn + từng AI) vào bảng `TradingDays`:
  tài sản đầu/cuối ngày, lãi/lỗ ngày, % so với rổ BQ-35, lãi luỹ kế, tiền/sức mua/tiền chờ về, số lệnh mua/bán, giá trị, phí+thuế,
  lãi đã chốt, số lượt AI (và lỗi), kế hoạch ngày + tổng kết sau phiên của AI, **danh mục cuối ngày** (giá vốn, giá đóng, cắt lỗ/mục tiêu, luận điểm).
- Xem chi tiết một ngày: danh mục cuối ngày, toàn bộ lệnh, từng lượt AI phân tích (nhận định, tin tức, quyết định), nhật ký.
- Hôm nay chưa chốt hiển thị "Tạm tính". Khi khởi động, các ngày đã qua còn thiếu được **dựng lại** từ snapshot tài sản (60 ngày gần nhất, không có danh mục cuối ngày).
- Nếu backend tắt lúc 15:05, sổ được chốt ngay khi chạy lại trong cùng ngày.

## Lệnh chờ khớp LO / ATO / ATC (trang cổ phiếu → ô Đặt lệnh)
- **Thị trường**: khớp ngay giá hiện tại, chỉ trong giờ giao dịch.
- **LO**: giá đặt phải đúng bước giá HOSE và trong biên độ ±7%. Mua khớp khi giá ≤ giá đặt, bán khi giá ≥ giá đặt. Đặt được ngoài giờ (cho phiên kế tiếp).
- **ATO** khớp lúc 9:15 (giá mở cửa), **ATC** khớp lúc 14:45 (giá đóng cửa). Hết phiên chưa khớp thì lệnh hết hiệu lực.
- Lệnh mua **giữ tiền** (LO theo giá đặt, ATO/ATC theo giá trần, cộng phí), lệnh bán giữ cổ phiếu, nên sức mua và số cổ phiếu khả dụng giảm tương ứng. Khớp hoặc bị từ chối đều báo ở chuông 🔔.
- Tiến trình `OrderMatcher` chạy mỗi 3 giây. Xem toàn bộ sổ lệnh ở menu 🧾 *Sổ lệnh & cảnh báo*.

## Cảnh báo giá & thông báo 🔔
- Loại cảnh báo: giá ≥ X, giá ≤ X, tăng/giảm trong ngày ≥ X%, khối lượng ≥ X lần bình quân 20 phiên. Kiểm tra mỗi 10 giây trong giờ giao dịch, báo một lần rồi tự tắt.
- Chuông góc trên: khớp lệnh chờ, cảnh báo giá, cầu dao AI ngắt, báo cáo chốt sổ cuối ngày (15:05).

## Cầu dao an toàn cho AI (Cấu hình AI → ⛔)
| Tuỳ chọn | Mặc định | Khi chạm |
|---|---|---|
| Lỗ trong ngày | 5% | AI ngừng mua/bán tới 8:00 phiên sau |
| Giảm từ đỉnh | 20% | AI dừng hẳn, chờ bạn bấm **Bật lại AI** (trang Quản lý AI) |
| Số lệnh AI/ngày | 20 | Lệnh mua vượt mức bị bỏ qua (lệnh bán vẫn được phép) |
| Lỗi liên tiếp | 5 | Dừng tới phiên sau (không tính lỗi tạm thời ⏳ như quá tải/mạng) |
| Thanh khoản | 5% KL TB20 | Khối lượng mỗi lệnh bị giảm xuống mức này |

Cắt lỗ/chốt lời tự động vẫn chạy khi cầu dao ngắt. Khi đang ngắt, lượt AI không gọi LLM nên không tốn quota.

## Biểu đồ: MA20/MA50 và điểm mua/bán
Ở biểu đồ đường của trang cổ phiếu có các nút **MA20**, **MA50** (trung bình theo số nến của khung đang xem) và **⇅ Lệnh**: mũi tên ▲ mua / ▼ bán của bạn và từng AI, mỗi người một màu.

## Backtest (menu 🧪)
Chạy thử bộ quy tắc của bot Heuristic trên nến ngày đã lưu, theo đúng luật T+2, phí, thuế, lô 100 và giới hạn thanh khoản. Kết quả gồm đường lợi nhuận so với rổ chia đều, sụt giảm tối đa, Sharpe, tỷ lệ thắng, nhật ký lệnh và lãi/lỗ theo mã. Không backtest được LLM (không có tin quá khứ, tốn phí).

## Tình trạng hệ thống (menu 🩺)
Hiển thị DB, độ mới của giá và tin, nhịp của từng tiến trình nền, số lệnh chờ/cảnh báo, và từng AI: lượt gần nhất, lượt kế tiếp, số lỗi hôm nay, cầu dao.

## Nhiều AI thi đấu (Gemini, ChatGPT, Heuristic)
Danh sách AI khai báo ở `Ai:Bots` (`appsettings.json`). Các AI cùng đọc một bộ tin + bảng giá, để so sánh với nhau và với bạn.

| Id | Provider | Model mặc định | Cần |
|---|---|---|---|
| `gemini` | `gemini` (Google AI Studio, `generateContent`) | `gemini-3.5-flash-lite` | Key free tại aistudio.google.com |
| `chatgpt` | `openai` (Responses API) | `gpt-6-luna` | Key OpenAI có nạp credit |
| `heuristic` | `heuristic` | — | Không cần key (đối chứng) |

**Thêm API key** (lưu trong user-secrets của máy, không nằm trong code/git), rồi khởi động lại backend:
```powershell
dotnet user-secrets set "Ai:Keys:gemini" "<GEMINI_KEY>" --project backend/StockAI.Api
dotnet user-secrets set "Ai:Keys:chatgpt" "<OPENAI_KEY>" --project backend/StockAI.Api
dotnet user-secrets list --project backend/StockAI.Api
```
Hoặc dùng biến môi trường `GEMINI_API_KEY` / `OPENAI_API_KEY`. AI thiếu key hiển thị “chưa bật” trong AI Arena.

Cách AI chơi: theo lịch của từng danh mục, AI trả về danh mục mục tiêu; hệ thống cân bằng về mục tiêu theo luật sàn (bán phần đã về trước, mua bằng sức mua sau, lô 100, giới hạn theo cấu hình). Bấm “Chơi ngay” trong khoảng `Ai:MinSecondsBetweenCalls` sẽ dùng lại phân tích cũ để tiết kiệm quota free.

Đổi model / thêm AI: sửa `Model`, thêm bot mới, hoặc dùng provider `openai-chat` + `BaseUrl` cho dịch vụ tương thích OpenAI. Lỗi từ nhà cung cấp (sai key, hết quota, sai tên model) hiện ngay trong AI Arena.

## Chạy dự án

4 project, mỗi project chạy ở một terminal **Git Bash**, đứng tại thư mục gốc `stock-lab`.

| Project | Thư mục | Cổng |
|---|---|---|
| BE auth | `backend/StockAI.Auth` | 5100 |
| BE api | `backend/StockAI.Api` | 5193 |
| FE auth (microfrontend) | `frontend-auth` | 4201 |
| FE shell | `frontend` | 4200 |

Cần có: .NET SDK, Node 22, Docker (nếu dùng DB local).

### 1. Database (chọn một)

**DB server (qua SSH tunnel).** Mở tunnel `5434 → 127.0.0.1:5433` trên VPS và giữ nguyên. Với Termius: Port Forwarding → Local, port `5434`, destination `127.0.0.1:5433`.

Lần đầu trên mỗi máy, chạy `scripts/use-server-db.ps1` để lưu chuỗi kết nối vào user-secrets (không nằm trong git). Khi đó backend local không chạy worker nền và không sửa schema của server.

**DB local.** Chạy `docker compose up -d` (Postgres cổng 5433). Đây là mặc định trong `appsettings.json`. Nếu máy đã lưu DB server trong user-secrets thì tắt bằng `scripts/use-server-db.ps1 -Off`.
DB mới tinh cần đặt `Auth__RootPassword=<mật khẩu>` khi chạy BE auth lần đầu để tạo tài khoản gốc `khaihq`.

### 2. Backend

```bash
cd backend/StockAI.Auth
DOTNET_ROLL_FORWARD=Major dotnet run --launch-profile http
```

```bash
cd backend/StockAI.Api
DOTNET_ROLL_FORWARD=Major dotnet run --launch-profile http
```

`DOTNET_ROLL_FORWARD=Major` chỉ cần khi máy không có runtime .NET 9. Trong PowerShell: `$env:DOTNET_ROLL_FORWARD = "Major"` rồi `dotnet run --launch-profile http`.

Kiểm tra: http://localhost:5100/api/auth/health và http://localhost:5193/api/health

### 3. Frontend

```bash
cd frontend-auth
npm install
node scripts/dev.js      # không dùng npm start: ng serve không phục vụ module expose
```

```bash
cd frontend
npm install
npm start
```

Mở http://localhost:4200

### Chạy ẩn cả 4 (Windows)

```powershell
powershell -ExecutionPolicy Bypass -File scripts\start-stockai.ps1   # bật
powershell -ExecutionPolicy Bypass -File scripts\stop-stockai.ps1    # tắt
```

Log nằm ở thư mục `logs/`. Script sẽ tắt tiến trình đang giữ các cổng 5193, 5100, 4200, 4201.

## Cấu hình (`backend/StockAI.Api/appsettings.json`)
| Khoá | Ý nghĩa |
|---|---|
| `ConnectionStrings:Default` | Chuỗi kết nối PostgreSQL |
| `Jwt:Key` | **Đổi khi deploy** |
| `Trading:*` | T+n, giờ CP về, ngày lễ, bật/tắt kiểm tra giờ giao dịch |
| `Ai:Bots` | Danh sách AI đối thủ (Id, Provider, Model, BaseUrl, Color, Enabled) |
| `Ai:Keys:{id}` | API key — đặt bằng user-secrets, **không** ghi vào file này |
| `Market:TickSeconds` / `NewsEverySeconds` | Tốc độ mô phỏng |

## API chính
| Method | Endpoint | Mô tả |
|---|---|---|
| POST | `/api/auth/register`, `/api/auth/login` | Đăng ký / đăng nhập |
| GET | `/api/market/stocks`, `/stocks/{sym}`, `/stocks/{sym}/candles`, `/index`, `/news` | Thị trường |
| GET/POST/DELETE | `/api/market/watchlist[/{sym}]` | Danh sách theo dõi |
| GET/POST | `/api/trading/portfolio`, `/orders`, `/reset` | Giao dịch của người chơi |
| GET | `/api/ai/bots` | Danh sách AI + trạng thái key |
| GET/PUT/POST | `/api/ai/{bot}/portfolio`, `/settings`, `/run`, `/runs` | Từng AI trader |
| GET | `/api/ai/compare` | So sánh bạn vs các AI |
| GET/POST/DELETE | `/api/trading/pending-orders[/{id}]` | Lệnh chờ LO/ATO/ATC: danh sách (`status=open\|all`), đặt, huỷ |
| GET/POST/DELETE | `/api/alerts[/{id}]` | Cảnh báo giá |
| GET/POST | `/api/notifications`, `/{id}/read`, `/read-all` | Thông báo (chuông) |
| POST | `/api/ai/{bot}/resume` | Bật lại AI sau khi cầu dao ngắt |
| GET | `/api/market/stocks/{sym}/my-trades` | Lệnh đã khớp của bạn + AI theo mã (điểm trên biểu đồ) |
| POST | `/api/backtest` | Backtest `{ days, initialCash, rebalanceEvery, config }` |
| GET | `/api/system/status` | Tình trạng hệ thống |
| GET | `/api/history/{human\|bot}/days`, `/days/{yyyy-MM-dd}` | Sổ phiên theo ngày / chi tiết một ngày |

## Cấu trúc
```
backend/StockAI.Api/
  Data/        Entities, DbContext, Seed
  Services/    MarketSimulator, NewsGenerator, TradingService, PerformanceService, Jwt
  Services/MarketData/ VnMarketDataClient (VPS + DNSE), RealMarketFeed
  Services/News/ RssNewsFeed, NewsTagger (gắn mã + sentiment)
  Services/Ai/ AiBotRegistry, LlmAdvisors (Gemini/OpenAI), HeuristicAdvisor, LlmPrompt, AiTraderService, AiTraderWorker
  Controllers/ Auth, Market, Trading, Ai
frontend/src/app/
  core/ (auth, api, models)  layout/ (shell)  shared/ (pipes, charts)
  pages/ login, market, stock, portfolio, ai-arena, news
```

## Ghi chú cho production
- Schema đang tạo bằng `EnsureCreated()`; chuyển sang EF Migrations khi cần thay đổi schema có dữ liệu.
- Thêm loại AI mới: cài một `IAiAdvisor` và thêm nhánh provider trong `AiBotRegistry`.
- Thay polling 3s bằng SignalR nếu có nhiều người dùng.
