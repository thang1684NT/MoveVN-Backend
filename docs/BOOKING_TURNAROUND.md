# Khoảng đệm 60 phút giữa booking

Đã triển khai quy tắc cố định `RentalAvailabilityRules.TurnaroundMinutes = 60`.

## Quy tắc lịch

- Booking mới phải nhận xe từ `EndDate` chuyến trước + 60 phút trở đi, và trả xe chậm nhất `StartDate` chuyến sau − 60 phút. Đúng 60 phút được phép; 59 phút bị chặn.
- Kiểm tra dùng thời điểm UTC; đầu vào không có offset được hiểu là giờ Việt Nam. Khoảng đệm qua nửa đêm vẫn đúng theo giờ, không làm tăng TotalDays, TotalAmount, DepositAmount hoặc PlatformFee.
- Các trạng thái đang giữ lịch: Pending, Approved, DepositPaid, Confirmed, InProgress, Returning.
- Returned/Completed giải phóng khoảng thuê nhưng giữ giờ chuẩn bị sau `InspectionReport.ActualReturnAt`. Biên bản cũ thiếu giờ này dùng EndDate làm dự phòng. Cùng quy tắc ở tìm xe, API lịch bận và kiểm tra booking.
- Ngày chủ xe chặn vẫn là ngày trọn vẹn theo lịch Việt Nam; không tự cộng khoảng đệm vào ngày chặn.
- Không sửa hoặc tự dời lịch booking có sẵn. Booking chưa trả cọc, thao tác gia hạn và check-in được kiểm tra bằng quy tắc hiện tại. Các cặp booking cũ quá sát cần chủ xe/nhân viên xử lý theo tình huống.

## Các điểm thực thi

- Tìm xe và trợ lý dùng truy vấn khả dụng chung. Tạo booking, duyệt và gia hạn dùng HasOverlapAsync.
- API availability bổ sung StartAt, EndAt, UnavailableFrom, UnavailableUntil và TurnaroundMinutes. Dữ liệu ngày cũ được giữ cho tương thích.
- Khách đặt qua trang chi tiết xe và trang tạo booking có ngày bận một phần vẫn chọn được phần giờ còn trống. Giờ nhận/giờ trả không hợp lệ bị vô hiệu hóa; khoảng thuê xuyên qua giờ bận không được xác nhận. Link truy vấn chứa giờ cũ cũng được kiểm tra, không chỉ thao tác bấm chọn.
- Có thông báo 60 phút vệ sinh không tính tiền thuê; lịch chủ xe có danh sách giờ chuẩn bị.
- Tạo link PayOS, nhận tiền PayOS và trả ví kiểm tra lại lịch đã được cam kết cùng lịch chủ chặn. Ví chưa trừ khi lịch xung đột; tiền PayOS đã nhận nhưng không còn phân bổ được vào booking thì về ví khách đúng một lần.
- Giữ cơ chế khách trả cọc trước thắng các yêu cầu Pending/Approved cạnh tranh: hủy các yêu cầu chưa trả tiền vi phạm cả khoảng đệm. Không hủy booking đã trả cọc để dành xe cho người thanh toán sau.
- Gia hạn phải giữ đủ giờ trước chuyến kế tiếp. Ký/thu thêm cọc không được dùng để vượt kiểm tra lịch.
- Xe chưa trả hoặc còn trong giờ chuẩn bị không được giao cho chuyến tiếp theo. Xác định ảnh hưởng chuyến trước xét cả `ActualReturnAt + 60 phút > StartDate` để không phạt mất cọc khách sau.

## Triển khai

- Đợt này không thêm cột hoặc migration mới. API cần migration checkout `20261007003925_HardenCheckoutReturnTime` đã có vì đọc ActualReturnAt; phải áp dụng migration đó nếu môi trường chưa có.
- Triển khai backend/frontend cùng phiên bản, khởi động lại API và worker. Không dựa vào giờ bị vô hiệu trên frontend để thay thế kiểm tra backend.
- Không đồng nghĩa đã có bước chủ xe xác nhận "xe đã sẵn sàng" riêng; vệ sinh/kiểm tra thực tế vẫn là trách nhiệm chủ xe. Không tự dời giờ đã hẹn của khách sau khi khách trước trả trễ.
- Kiểm thử với PostgreSQL staging và nhiều tiến trình API/Redis trước vận hành: thanh toán đồng thời ở hai mép khoảng đệm, gia hạn với booking kế tiếp và trả muộn qua nửa đêm. Test sinh SQL offline xác nhận truy vấn dịch được, chưa thay thế kiểm thử DB thực.

## Kiểm tra

- Build backend và kiểm tra kiểu dữ liệu frontend đạt.
- Nhóm backend liên quan: 130 test đạt.
- Toàn bộ backend: 723 đạt, 19 bỏ qua, 4 lỗi nền trước đó (danh mục xe và múi giờ lịch thuê); không có lỗi mới.
- Frontend: 7 test quy tắc thời gian và 2 test giao diện Chrome đạt.
- Lệnh kiểm thử UI: `npx playwright test --config=playwright.turnaround.config.ts --reporter=line`. Cấu hình dùng Chrome có sẵn và Vite cục bộ, không gọi API thật.
