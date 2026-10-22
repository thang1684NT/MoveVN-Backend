# Thống kê hiệu quả đội xe của chủ xe

## Truy cập

- Web: vai trò **Chủ xe**, trang Tổng quan `/owner` hoặc menu **Thống kê đội xe** `/owner/statistics`.
- Mobile: vai trò **Chủ xe**, tab **Tổng quan**. Bản làm việc Android nằm ở `D:\MoveVN-Mobile-Android`.
- `GET /api/owner/analytics` trả thống kê; `GET /api/owner/analytics/export` trả file `.xlsx`.
- Hai API đều yêu cầu role `Owner`. Chủ xe được lấy từ danh tính đăng nhập, không nhận `ownerId` từ query. Lọc xe của người khác trả 404, không trả thông tin xe.

## Bộ lọc

`fromDate`, `toDate`: ngày Việt Nam, định dạng `yyyy-MM-dd`; chọn đủ hai ngày, tối đa 366 ngày, không chọn tương lai. Mặc định 30 ngày đến hôm nay.

`granularity`: `day`, `week` (tuần bắt đầu thứ Hai), `month`.

`vehicleId`: bỏ trống để xem cả đội xe, hoặc chọn một xe thuộc chủ xe.

`sort`: `income`, `bookings`, `utilization`. `page` từ 1; `pageSize` từ 1 đến 50. Phân trang chỉ tác động bảng xe, không thay đổi KPI, xu hướng hoặc top 5. Xuất Excel bao gồm **tất cả xe khớp bộ lọc**, không chỉ trang đang xem.

Ví dụ: `/api/owner/analytics?fromDate=2026-10-01&toDate=2026-10-21&granularity=week&sort=income&page=1&pageSize=10`.

## Các mốc tính độc lập

1. **Yêu cầu mới:** booking có `CreatedAt` trong kỳ.
2. **Đơn hợp lệ / xe được đặt nhiều nhất:** trong nhóm yêu cầu mới, trạng thái hiện tại là Approved, Confirmed, DepositPaid, InProgress, Returning, Returned hoặc Completed. Loại Pending, Cancelled, Rejected. Kết quả phản ánh trạng thái khi đọc báo cáo.
3. **Chuyến hoàn tất:** booking hiện Completed, theo `CompletedAt`, hoặc lần đầu chuyển sang Completed trong `BookingStatusHistory` khi thiếu `CompletedAt`. Không dùng `UpdatedAt`. Booking đặt từ kỳ trước vẫn có thể hoàn tất trong kỳ này. Thiếu cả hai nguồn ngày được cảnh báo và không đoán ngày hoàn tất.
4. **Giá trị chuyến hoàn tất:** tổng `Booking.TotalAmount` của các chuyến ở mục 3. Đây là giá trị đơn, không phải thu nhập thực nhận, lợi nhuận hoặc số dư ngân hàng.
5. **Thu nhập qua ví / xe có thu nhập cao nhất:** tổng giao dịch Completed của ví chính chủ, liên kết booking cũng thuộc chủ xe: BookingEarning + SponsorSubsidy + BookingEarningReversal, theo `WalletTransaction.CreatedAt`. Giữ nguyên dấu âm của điều chỉnh; không tính các trạng thái Pending/Failed. BookingEarning có thể gồm khoản bù hủy booking. Nạp/rút tiền, cọc đang giữ, thanh toán trực tiếp và bồi thường tranh chấp không được cộng vào chỉ số này. Khoản đã rút khỏi ví không làm giảm thu nhập đã ghi nhận.
6. **Ngày có lịch thuê:** khoảng thuê của booking ở trạng thái hợp lệ giao với kỳ báo cáo. Quy về ngày lịch Việt Nam; lấy hợp các ngày theo từng xe để không đếm trùng lịch chồng. Ngày trả đúng 00:00 không tính thêm. Mẫu số chỉ bắt đầu từ ngày xe được tạo. Đây là tỷ lệ lịch thuê trên ngày xe tồn tại; không giả định xe thực sự đã chạy hoặc loại ngày khóa lịch/chưa duyệt khi không có lịch sử trạng thái tương ứng.
7. **Tỷ lệ hủy:** số booking được tạo trong kỳ hiện Cancelled / tổng yêu cầu tạo trong kỳ. Rejected hiển thị riêng.
8. **Đánh giá:** đánh giá công khai trong kỳ của đúng khách thuê booking và đúng xe; không tính đánh giá của chủ xe cho khách. Chưa có dữ liệu trả `null`, không giả lập 0 sao.
9. **Xe chưa có đơn hợp lệ:** xe tồn tại trước cuối kỳ nhưng không có đơn hợp lệ được tạo trong kỳ. Một xe vẫn có thể đang chạy chuyến đặt từ kỳ trước; chỉ số không có nghĩa xe đang trống ngay lúc này.

Mọi khoảng ngày đều dùng `[00:00 ngày đầu, 00:00 ngày sau ngày cuối)` ở UTC+7. Kỳ so sánh liền trước có cùng số ngày. Gợi ý kiểm tra tỷ lệ hủy chỉ xuất hiện từ 30% với ít nhất 5 yêu cầu; đây là gợi ý xem xét, không tự đổi giá/lịch hoặc xử lý booking.

## Giao diện và xuất file

- Biểu đồ hỗ trợ chọn chỉ số, xem điểm theo kỳ, bàn phím trên web và chạm cột trên mobile.
- Top 5 theo số đơn hợp lệ và top 5 theo thu nhập qua ví; chọn xe để lọc báo cáo.
- Bảng hiệu quả gồm cả xe chưa có đơn, có sắp xếp và phân trang.
- Hiển thị trạng thái đang tải, không có dữ liệu, lỗi có thử lại; hủy yêu cầu cũ khi thay bộ lọc, tránh ghi đè dữ liệu mới.
- File Excel có các sheet **Thông tin**, **Tổng quan**, **Xu hướng**, **Hiệu quả xe**, cùng định nghĩa và kỳ so sánh. Tiền/số lượng là ô số, nội dung tên xe/biển số là văn bản, không thực thi công thức Excel.
- Trên Android/iOS, **Xuất Excel** mở hộp chia sẻ/lưu của hệ điều hành; file cache được xóa sau khi chia sẻ. Dùng development build có các thư viện đã khai báo trong package.json, bao gồm `expo-sharing`.

## Kiểm thử và dữ liệu

Không có migration mới cho chức năng này. Báo cáo chỉ đọc dữ liệu và không gọi quy trình thanh toán, rút tiền, hủy đơn hoặc xử lý tranh chấp.

Kiểm thử backend sử dụng SQLite trong bộ nhớ và TestServer: cách ly chủ xe/role, giao dịch ví chính chủ, các mốc tạo/hoàn tất/giao dịch, ranh giới UTC+7, hợp ngày thuê, so sánh kỳ, điều chỉnh âm, lọc/phân trang và tính toàn vẹn file Excel.

Web Playwright và mobile Vitest dùng API giả lập, không gọi database hay dịch vụ thanh toán thật. Xuất Expo web được dùng để kiểm tra bản dựng và bố cục mobile; chưa thay thế thao tác chạy trên thiết bị Android thật.
