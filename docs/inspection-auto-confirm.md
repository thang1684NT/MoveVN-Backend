# Tự duyệt biên bản nhận/trả xe

Admin → Cấu hình hệ thống → Đặt xe:

- `checkin_report_auto_confirm_enabled`: bật/tắt tự duyệt biên bản nhận xe.
- `checkin_report_auto_confirm_hours`: thời gian chờ 1–720 giờ, mặc định 1.
- `checkout_report_auto_confirm_enabled`: bật/tắt tự duyệt biên bản trả xe.
- `checkout_report_auto_confirm_hours`: thời gian chờ 1–720 giờ, mặc định 1.

Hai công tắc mới mặc định **tắt**. Không cần migration: cấu hình được bổ sung qua cơ chế defaults hiện có. Cấu hình sử dụng cache hệ thống hiện có; cập nhật Admin vô hiệu hóa shared cache. Không sửa cấu hình đang lưu của bước chủ xe xác nhận nhận lại xe (`checkout_auto_confirm_*`).

Hangfire `inspection-auto-confirm` quét mỗi phút, độc lập job tự hủy booking. Không bảo đảm chính xác tới giây: tự duyệt ở lần quét thành công sau hạn. Hết hạn trong thời gian worker dừng thì xử lý khi worker hoạt động lại.

Hạn tính từ lần lập/lập lại biên bản hoặc revision mới nhất; sửa biên bản bắt đầu lại thời gian chờ. Worker kiểm tra lại phiên bản, trạng thái, config và tranh chấp trong transaction; sử dụng Booking.Revision và các guard bàn giao hiện có. Không tự tạo biên bản, không bỏ qua hợp đồng hiệu lực/check-in availability, không duyệt biên bản đang yêu cầu lập lại hoặc có tranh chấp.

Check-in: DepositPaid → InProgress. Check-out: Returning/InProgress → Returned. Completed và giải ngân vẫn theo quy trình riêng. Tự duyệt check-out chuyển phụ phí PendingConfirmation → Unpaid, không tự thu ví tại bước duyệt và không ghi tiền đã thanh toán. Các quy trình thanh toán/đối soát có sẵn tiếp tục áp dụng. Lịch sử và SQL audit ghi actor System, ChangedBy null; thông báo cho khách và chủ xe. Retry lượt đã chuyển trạng thái không lặp hiệu ứng.

Validation: regression tests InspectionAutoConfirmTests (deadline, config, latest revision, stale version, dispute, active contract, retry/system audit/no wallet collection); existing check-in/checkout payment/revision tests; Admin Playwright desktop/mobile. In-memory tests không chứng minh transaction rollback thực tế trên PostgreSQL.
