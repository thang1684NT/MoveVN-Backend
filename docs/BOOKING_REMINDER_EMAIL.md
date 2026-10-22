# Email nhắc lịch nhận và trả xe

`BookingReminderBackgroundService` tạo thông báo `BookingReminder` qua `NotificationService`.

- Nhận xe: booking `DepositPaid`, trong khoảng từ thời điểm quét đến giờ hiện tại + `checkin_reminder_hours`, chưa có biên bản `CheckIn`.
- Trả xe: booking `InProgress`, trong khoảng từ thời điểm quét đến giờ hiện tại + `checkout_reminder_hours`, chưa có biên bản `CheckOut`.
- Hai khoảng nhắc mặc định là 2 giờ. Tác vụ chạy khi API khởi động và quét tiếp mỗi `booking_reminder_scan_minutes` (mặc định 5 phút, giới hạn 1–5 phút). `booking_reminder_enabled` điều khiển tác vụ.
- Khách hàng và chủ xe nhận kênh `Both` (app + email); nhân viên đang hoạt động nhận trong app. Người dùng trùng vai trò chỉ nhận một lời nhắc cho cùng booking/lịch.
- Tiêu đề/nội dung tiếng Việt, có mã booking và giờ nhận/trả theo UTC+7, không phụ thuộc múi giờ máy chủ. Thông báo trong app có liên kết tới booking theo vai trò.
- Mỗi loại lời nhắc dùng khóa `booking:{id}:{CheckIn|CheckOut}:{scheduledTime:yyyyMMddHHmm}:{userId}`. Quét lại cùng lịch dùng lại thông báo; thay đổi lịch có khóa mới.
- Quét hết các trang 50 booking bằng ID, không bị chặn ở 50 booking đầu đã có lời nhắc.

## Gửi email

`NotificationService` kiểm tra `notification_email_enabled`, địa chỉ email và `NotificationPreference.EmailEnabled`. Khi được phép, `QueuedEmailSender` ghi email `Notification` ở trạng thái `Pending` vào `EmailLogs`; thông báo trong app vẫn có nếu người dùng tắt email hoặc không có địa chỉ email.

`EmailDeliveryBackgroundService` lấy hàng đợi mỗi 3 giây và giao qua SMTP. SMTP lỗi thì thử lại theo cơ chế sẵn có, tối đa 3 lần. Cần cấu hình SMTP hoạt động (`SMTP_HOST`, `SMTP_FROM_EMAIL`, cổng, xác thực/SSL theo máy chủ), đồng thời không đặt `NOTIFICATION_EMAIL_ENABLED=false`. Nếu thiếu SMTP hoặc tắt gửi email ở môi trường, worker ghi `Skipped`; không coi đó là thư đã gửi.

Các lời nhắc mới dùng cùng cơ chế chống trùng sẵn có. Lời nhắc `InApp` đã tồn tại trước cập nhật không tự gửi email bổ sung. Bản cập nhật không cần migration riêng.

## Kiểm thử

`BookingReminderEmailTests` chạy từ tác vụ nhắc lịch qua `NotificationService`, repository và `QueuedEmailSender` thật với database InMemory. Kiểm tra hàng đợi email, app, lịch UTC+7, quét lặp, đổi lịch, đủ điều kiện/trạng thái/biên bản, hơn 50 booking, cấu hình giờ nhắc, email bị tắt hoặc thiếu địa chỉ. Không gọi SMTP trong các test này.
