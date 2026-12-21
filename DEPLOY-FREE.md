# Deploy thử nghiệm miễn phí: Render + Supabase + GitHub Pages

| Phần | Dịch vụ (gói Free) | Địa chỉ sau khi xong |
|---|---|---|
| Backend .NET | **Render** Web Service (Docker, vùng Singapore) | `https://stockai-api.onrender.com/api` |
| Database | **Supabase** Postgres (vùng Singapore) | — |
| Frontend Angular | **GitHub Pages** (GitHub Actions tự build) | `https://khaihieu231.github.io/stock-AI-FE/` |
| Giữ backend không ngủ | **UptimeRobot** (ping 5 phút/lần) | — |

Code nằm ở **2 repo riêng**:

| Repo | Thư mục trên máy | File deploy có sẵn |
|---|---|---|
| [khaihieu231/stock-AI](https://github.com/khaihieu231/stock-AI) (backend) | `C:\Project\StockAI\backend\StockAI.Api` | `Dockerfile`, `.dockerignore`, `render.yaml`, `.gitignore` |
| [khaihieu231/stock-AI-FE](https://github.com/khaihieu231/stock-AI-FE) (frontend) | `C:\Project\StockAI\frontend` | `src/environments/environment.prod.ts`, `.github/workflows/deploy-pages.yml` |

Image Docker đã được build và chạy thử trên máy: tự tạo DB, tải 400 phiên giá và tin tức, CORS và đăng nhập đều ổn, dùng khoảng 90 MB RAM.

> ⚠️ Bản cloud là **hệ thống riêng với DB mới**. Tài khoản `demo` và lịch sử trên máy **không** tự chuyển lên; bạn đăng ký tài khoản mới trên web cloud.
> Nếu cả máy bạn và cloud cùng bật Gemini tự chơi với **cùng một API key**, quota bị dùng gấp đôi. Khi chạy thử cloud, nên tắt "Tự động" của Gemini ở bản máy, hoặc dùng key khác.

---

## Bước 0 — Commit và push 2 repo
Backend chưa có commit nào. `.gitignore` đã loại `bin/`, `obj/` và `*.user`.
```powershell
cd C:\Project\StockAI\backend\StockAI.Api
git add .
git status
git commit -m "Backend StockAI + Dockerfile cho Render"
git push -u origin master
```
Frontend: commit thêm workflow GitHub Pages rồi push.
```powershell
cd C:\Project\StockAI\frontend
git add .github
git commit -m "Workflow deploy GitHub Pages"
git push -u origin master
```
- Repo **stock-AI-FE** phải để **public** thì GitHub Pages mới miễn phí. Repo backend để private được, Render vẫn đọc được qua tài khoản GitHub đã kết nối.
- Không có key nào nằm trong code: key Gemini nằm trong user-secrets trên máy và biến môi trường trên Render.
- Lần push frontend đầu tiên, workflow sẽ **báo lỗi "Chưa đặt biến API_URL"**. Đó là bình thường, làm xong Bước 4 rồi chạy lại.

## Bước 1 — Tạo database trên Supabase
1. https://supabase.com → **New project**. Region: **Southeast Asia (Singapore)**. Đặt một Database Password và ghi lại.
2. Vào project → nút **Connect** → tab **Session pooler**. Copy chuỗi dạng:
   `postgresql://postgres.<mã-project>:[YOUR-PASSWORD]@aws-0-ap-southeast-1.pooler.supabase.com:5432/postgres`
3. Thay `[YOUR-PASSWORD]` bằng mật khẩu thật.
   - Nếu mật khẩu có ký tự đặc biệt (`@ # / : ?` …), hãy mã hoá URL, ví dụ `@` thành `%40`. Hoặc đặt mật khẩu chỉ gồm chữ và số cho đơn giản.
4. Dùng **Session pooler** (cổng 5432):
   - Không dùng *Direct connection*: chỉ có IPv6, Render không kết nối được.
   - Không dùng *Transaction pooler* (cổng 6543): không hợp với EF Core.

Backend tự tạo bảng khi chạy lần đầu, bạn không phải chạy SQL gì.

## Bước 2 — Tạo backend trên Render
1. https://render.com → đăng nhập bằng GitHub → **New → Blueprint** → chọn repo `StockAI`. Render đọc `render.yaml`.
2. Điền các biến được hỏi:

   | Biến | Giá trị |
   |---|---|
   | `DATABASE_URL` | Chuỗi Session pooler ở Bước 1 (đã thay mật khẩu) |
   | `Cors__Origins__0` | `https://khaihieu231.github.io`. Chỉ ghi origin, **không** có `/stock-AI-FE` phía sau |
   | `Ai__Keys__gemini` | API key Gemini của bạn. Để trống thì Gemini "chưa bật", Heuristic vẫn chạy |

   `Jwt__Key` được Render tự sinh ngẫu nhiên.
3. **Apply**. Lần đầu build mất khoảng 5–10 phút.
4. Mở `https://<tên-service>.onrender.com/api/health`. Thấy `{"status":"ok",…}` là xong.
   - Tên service mặc định là `stockai-api`. Nếu tên đã có người dùng, Render thêm hậu tố; xem URL thật trên dashboard.

## Bước 3 — Giữ backend không ngủ (UptimeRobot)
Gói Free của Render tắt server sau 15 phút không có ai truy cập. Khi đó AI tự chơi, khớp lệnh và cảnh báo đều dừng.
1. https://uptimerobot.com → đăng ký → **Add New Monitor**.
2. Loại **HTTP(s)**, URL `https://<tên-service>.onrender.com/api/health`, chu kỳ **5 minutes**.

Render Free cho 750 giờ/tháng, đủ cho 1 service chạy suốt tháng.

## Bước 4 — Đăng frontend lên GitHub Pages
1. Repo trên GitHub → **Settings → Pages** → Source: **GitHub Actions**.
2. **Settings → Secrets and variables → Actions → tab Variables → New repository variable**:
   - Name `API_URL`
   - Value `https://<tên-service>.onrender.com/api`
3. Tab **Actions** → workflow "Deploy frontend to GitHub Pages" → **Run workflow**.
   - Từ đó về sau, mỗi lần push thay đổi trong `frontend/`, web tự build lại.
4. Khoảng 2 phút sau, mở **https://khaihieu231.github.io/stock-AI-FE/**

## Bước 5 — Kiểm tra
1. Mở web Pages → **Đăng ký** tài khoản mới → đăng nhập.
2. Menu **🩺 Tình trạng hệ thống**: mọi mục phải ✅.
   - **Điểm cần xem kỹ nhất là "Bảng giá (VPS/DNSE)"**. Mình chưa kiểm chứng được việc các API giá Việt Nam có trả dữ liệu cho máy chủ đặt ở Singapore hay không.
   - Nếu mục này ❌, xem log trên Render (tab **Logs**, tìm `quotes` hoặc `bars`) và báo mình.
3. Bấm thẳng một link sâu, ví dụ `…/stock-AI-FE/stock/FPT`: trang phải mở được (nhờ `404.html`).
4. Vào AI Arena, bật Gemini tự chơi nếu muốn.

## Lỗi thường gặp
| Hiện tượng | Nguyên nhân / cách sửa |
|---|---|
| Web báo "Không kết nối được máy chủ" | Sai biến `API_URL` (phải có `/api` ở cuối), backend đang build/ngủ, hoặc `Cors__Origins__0` không khớp origin của Pages |
| Render log: `Đặt biến môi trường Jwt__Key…` | Thiếu `Jwt__Key`. Thêm chuỗi ngẫu nhiên từ 32 ký tự trở lên trong tab Environment |
| Render log: lỗi kết nối DB / `Tenant or user not found` | Sai chuỗi Supabase: phải là Session pooler, user dạng `postgres.<mã-project>`, mật khẩu đã thay và mã hoá ký tự đặc biệt |
| Trang trắng trên Pages | Workflow chưa đặt `API_URL`, hoặc sai `--base-href` (xem tab Actions) |
| Web chậm 30–60 giây lần đầu | Backend vừa ngủ dậy. Kiểm tra UptimeRobot |

## Giới hạn của gói free
- Render Free: 512 MB RAM, 0,1 CPU. Server tự khởi động lại mỗi lần deploy, có thể chậm ở lần tải đầu.
- Supabase Free: DB 500 MB, đủ dùng nhiều tháng. Project tạm dừng nếu 7 ngày không có hoạt động; backend chạy liên tục nên không bị.
- Sau này có VPS: dùng đúng `Dockerfile` này:
  ```bash
  docker build -t stockai-api backend/StockAI.Api
  docker run -d -p 8080:8080 -e DATABASE_URL=... -e Jwt__Key=... -e Cors__Origins__0=... -e Ai__Keys__gemini=... stockai-api
  ```
  Postgres cùng máy không có SSL thì thêm `?sslmode=disable` vào cuối `DATABASE_URL`.
