-- ============================================================================
-- Seed dữ liệu demo cho trang "Lịch sử voucher" (mobile + web)
--
-- Tạo 3 voucher cho MỘT tài khoản khách hàng:
--   1) DEMO-HIST-EXPIRED   : đã hết hạn (end_at < now), chưa dùng -> "Không hợp lệ"
--   2) DEMO-HIST-EXPIRED-2 : đã hết hạn (end_at < now), chưa dùng -> "Không hợp lệ"
--   3) DEMO-HIST-USED      : còn hạn (end_at > now), đã dùng      -> "Đã sử dụng"
--
-- Ngày tháng được đặt đúng logic:
--   - Voucher không hợp lệ: start_at < end_at < now, used_at = NULL.
--   - Voucher đã dùng     : start_at < claimed_at < used_at < end_at.
--
-- CÁCH CHẠY (quan trọng)
--   Supabase Dashboard -> SQL Editor.
--   Bôi đen TOÀN BỘ file (Ctrl+A) rồi bấm Run — đừng chỉ chạy 1 dòng.
--   Sửa đúng email tài khoản khách hàng ở dòng có chữ "ĐỔI EMAIL Ở ĐÂY".
--   File này là SQL thuần, không dùng biến/DO block, chạy lại không tạo trùng.
--
-- SAU KHI CHẠY
--   Restart API backend (bản cập nhật VoucherClaimService mới trả claim hết hạn
--   về ví), rồi tải lại app/web.
-- ============================================================================

-- Dọn voucher "hết lượt" do phiên bản seed trước tạo ra (nếu có),
-- để tab Không hợp lệ chỉ còn các voucher thực sự đã hết hạn.
DELETE FROM voucher_claims
WHERE promotion_id IN (SELECT id FROM "Promotions" WHERE code = 'DEMO-HIST-EXHAUSTED');
DELETE FROM "Promotions" WHERE code = 'DEMO-HIST-EXHAUSTED';

WITH cust AS (
    SELECT id AS customer_id
    FROM "Users"
    WHERE lower(email) = lower('customer@example.com')  -- <<< ĐỔI EMAIL Ở ĐÂY
    LIMIT 1
),
promos AS (
    INSERT INTO "Promotions"
        (code, name, description, discount_type, discount_value, min_order_amount,
         vehicle_type, who_bears, start_at, end_at, max_usage_count, usage_count,
         is_active, approval_status, created_by_role, created_at, updated_at)
    VALUES
        -- Hết hạn: bắt đầu cách đây 10 ngày, kết thúc cách đây 3 ngày.
        ('DEMO-HIST-EXPIRED', 'Voucher demo đã hết hạn',
         'Dữ liệu demo cho tab Không hợp lệ (voucher hết hạn).',
         'Fixed', 30000, 100000,
         'All', 'System',
         now() - interval '10 days', now() - interval '3 days', 100, 1,
         true, 'Approved', 'Admin', now(), now()),

        -- Hết hạn: bắt đầu cách đây 20 ngày, kết thúc cách đây 1 ngày.
        ('DEMO-HIST-EXPIRED-2', 'Voucher demo hết hạn thứ hai',
         'Dữ liệu demo thứ hai cho tab Không hợp lệ (voucher hết hạn).',
         'Percentage', 20, 150000,
         'Motorbike', 'System',
         now() - interval '20 days', now() - interval '1 day', 100, 1,
         true, 'Approved', 'Admin', now(), now()),

        -- Đã dùng: còn hạn tới 7 ngày tới, đã dùng cách đây 1 ngày.
        ('DEMO-HIST-USED', 'Voucher demo đã sử dụng',
         'Dữ liệu demo cho tab Đã sử dụng.',
         'Fixed', 50000, 200000,
         'All', 'System',
         now() - interval '3 days', now() + interval '7 days', 100, 1,
         true, 'Approved', 'Admin', now(), now())
    ON CONFLICT (code) DO UPDATE SET
        name = EXCLUDED.name,
        description = EXCLUDED.description,
        discount_type = EXCLUDED.discount_type,
        discount_value = EXCLUDED.discount_value,
        min_order_amount = EXCLUDED.min_order_amount,
        vehicle_type = EXCLUDED.vehicle_type,
        who_bears = EXCLUDED.who_bears,
        start_at = EXCLUDED.start_at,
        end_at = EXCLUDED.end_at,
        max_usage_count = EXCLUDED.max_usage_count,
        usage_count = EXCLUDED.usage_count,
        is_active = EXCLUDED.is_active,
        approval_status = EXCLUDED.approval_status,
        updated_at = now()
    RETURNING id, code
)
INSERT INTO voucher_claims (customer_id, promotion_id, claimed_at, used_at, booking_id)
SELECT
    c.customer_id,
    p.id,
    -- claimed_at luôn nằm trong khoảng start_at..end_at của từng voucher.
    CASE p.code
        WHEN 'DEMO-HIST-EXPIRED'   THEN now() - interval '5 days'
        WHEN 'DEMO-HIST-EXPIRED-2' THEN now() - interval '2 days'
        ELSE now() - interval '2 days'
    END,
    -- Chỉ voucher DEMO-HIST-USED mới có used_at; hai voucher hết hạn để NULL.
    CASE WHEN p.code = 'DEMO-HIST-USED' THEN now() - interval '1 day' ELSE NULL END,
    NULL
FROM cust c
CROSS JOIN promos p
ON CONFLICT (customer_id, promotion_id) DO UPDATE SET
    claimed_at = EXCLUDED.claimed_at,
    used_at = EXCLUDED.used_at;

-- Kiểm tra kết quả: phải ra 2 dòng "Không hợp lệ — hết hạn" + 1 dòng "Đã sử dụng".
-- Nếu không ra dòng nào => email sai hoặc tài khoản chưa tồn tại trong bảng "Users".
SELECT p.code,
       p.name,
       to_char(p.start_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI') AS bat_dau,
       to_char(p.end_at   AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI') AS ket_thuc,
       to_char(c.used_at  AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI') AS da_dung,
       CASE
           WHEN c.used_at IS NOT NULL THEN 'Đã sử dụng'
           WHEN p.end_at < now() THEN 'Không hợp lệ — hết hạn'
           WHEN p.max_usage_count > 0 AND p.usage_count >= p.max_usage_count
               THEN 'Không hợp lệ — hết lượt'
           ELSE 'Ví chính'
       END AS phan_loai
FROM voucher_claims c
JOIN "Promotions" p ON p.id = c.promotion_id
WHERE p.code IN ('DEMO-HIST-EXPIRED', 'DEMO-HIST-EXPIRED-2', 'DEMO-HIST-USED')
ORDER BY p.code;

-- Dọn dữ liệu demo khi không cần nữa:
-- DELETE FROM voucher_claims
-- WHERE promotion_id IN (SELECT id FROM "Promotions" WHERE code LIKE 'DEMO-HIST-%');
-- DELETE FROM "Promotions" WHERE code LIKE 'DEMO-HIST-%';
