# Check-in sớm

Cho phép lập biên bản và xác nhận check-in từ 2 giờ trước `StartDate` khi
booking đã đặt cọc (`DepositPaid`) và xe trống. Cả Owner, Customer và thao tác
xác nhận thay của Staff/Admin dùng cùng quy tắc. Yêu cầu hợp đồng Active cho
Customer vẫn áp dụng.

Trong khoảng nhận sớm, chặn nếu có booking khác trùng `[now, StartDate)`,
lịch khóa của chủ xe hoặc chuyến khác đang `InProgress`, kể cả đã quá giờ trả
dự kiến. Booking hiện tại được loại khỏi truy vấn trùng lịch.

Xác nhận nhận xe dùng cùng Redis lock theo xe với tạo booking. Thời điểm nhận
thực tế được ghi trong `BookingStatusHistory`; truy vấn xe trống và lịch xe
dùng thời điểm này để giữ cả khoảng nhận sớm. Không đổi giờ thuê đã đặt hoặc
tính lại tiền thuê vì nhận sớm.

Booking detail trả `canCheckInNow`, `checkInOpensAt` và
`checkInUnavailableReason` để web/mobile hiển thị theo kết quả backend.
Client nên tải lại chi tiết để cập nhật khi thời gian hoặc lịch xe thay đổi;
backend luôn kiểm tra lại khi thực hiện thao tác.

Audit log của check-in chứa `scheduledStartDate` và
`performedBeforeScheduledPickup` bên cạnh người thực hiện, biên bản và trạng thái.
