-- Một lần, sau khi đã chạy bản có microservice auth (bảng Users đã ở schema auth, có cột Role):
--  1) Đổi tài khoản 'demo' (đang giữ toàn bộ dữ liệu: danh mục, danh mục thật, lịch sử AI) thành 'khaihq' = SuperAdmin.
--     Mật khẩu giữ nguyên như của demo; đăng nhập xong vào "Hồ sơ của tôi" để đổi.
--  2) Xoá 3 tài khoản test cùng toàn bộ dữ liệu của chúng.
-- Chạy lại nhiều lần không sao (bước đã làm thì bỏ qua). Tất cả trong một transaction: lỗi là không đổi gì.
BEGIN;

DO $$
DECLARE demo_id int;
BEGIN
  IF to_regclass('auth."Users"') IS NULL THEN
    RAISE EXCEPTION 'Chưa có auth."Users": chạy bản API/auth mới ít nhất 1 lần trước.';
  END IF;
  IF EXISTS (SELECT 1 FROM auth."Users" WHERE "Username" = 'khaihq') THEN
    RAISE NOTICE 'khaihq đã tồn tại → chỉ đảm bảo quyền SuperAdmin';
    UPDATE auth."Users" SET "Role" = 'SuperAdmin', "IsLocked" = false WHERE "Username" = 'khaihq' AND "Role" <> 'SuperAdmin';
  ELSE
    SELECT "Id" INTO demo_id FROM auth."Users" WHERE "Username" = 'demo';
    IF demo_id IS NULL THEN RAISE EXCEPTION 'Không thấy tài khoản demo'; END IF;
    UPDATE auth."Users"
       SET "Username" = 'khaihq',
           "FullName" = CASE WHEN lower("FullName") IN ('demo', '') THEN 'khaihq' ELSE "FullName" END,
           "Role" = 'SuperAdmin', "IsLocked" = false, "TokenVersion" = "TokenVersion" + 1
     WHERE "Id" = demo_id;
    RAISE NOTICE 'Đã đổi demo (id %) thành khaihq / SuperAdmin', demo_id;
  END IF;
  -- Chỉ một SuperAdmin
  UPDATE auth."Users" SET "Role" = 'Admin', "TokenVersion" = "TokenVersion" + 1
   WHERE "Role" = 'SuperAdmin' AND "Username" <> 'khaihq';
END $$;

CREATE TEMP TABLE _del ON COMMIT DROP AS
  SELECT "Id" FROM auth."Users" WHERE "Username" IN ('aitest700509', 'hist13708', 'qa24069');
CREATE TEMP TABLE _delp ON COMMIT DROP AS
  SELECT "Id" FROM "Portfolios" WHERE "UserId" IN (SELECT "Id" FROM _del);

DELETE FROM "Orders"      WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "Trades"      WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "Holdings"    WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "AiRuns"      WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "AiJournal"   WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "TradingDays" WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "Snapshots"   WHERE "PortfolioId" IN (SELECT "Id" FROM _delp);
DELETE FROM "Portfolios"  WHERE "Id" IN (SELECT "Id" FROM _delp);
DELETE FROM "PriceAlerts"   WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "Notifications" WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "Watchlist"     WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "AiChat"        WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "RealTrades"    WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "RealCashFlows" WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "RealAccounts"  WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM "RealPlans"     WHERE "UserId" IN (SELECT "Id" FROM _del);
DELETE FROM auth."Users"    WHERE "Id" IN (SELECT "Id" FROM _del);

SELECT u."Id", u."Username", u."Role", u."IsLocked",
       (SELECT count(*) FROM "Portfolios" p WHERE p."UserId" = u."Id") AS portfolios,
       (SELECT count(*) FROM "RealTrades" r WHERE r."UserId" = u."Id") AS real_trades,
       (SELECT count(*) FROM "AiRuns" a JOIN "Portfolios" p ON p."Id" = a."PortfolioId" WHERE p."UserId" = u."Id") AS ai_runs
  FROM auth."Users" u ORDER BY u."Id";

COMMIT;
