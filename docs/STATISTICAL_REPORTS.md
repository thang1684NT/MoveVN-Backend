# Báo cáo thống kê Admin / Staff

## Truy cập

- Web Admin: `/admin/reports`.
- Web Staff: `/staff/reports`.
- Menu: **Báo cáo thống kê**.
- API: `GET /api/reports/statistics` và `GET /api/reports/statistics/export`.
- Cả hai API yêu cầu JWT có role `Admin` hoặc `Staff`. Customer/Owner không được truy cập.

Ví dụ query:

```text
?fromDate=2026-09-01&toDate=2026-09-30&granularity=day
```

`granularity`: `day`, `week` hoặc `month`. Hai ngày phải có cùng lúc; bỏ cả hai sẽ dùng 30 ngày gần nhất theo UTC+7. Ngày bắt đầu/kết thúc đều được tính, tối đa 366 ngày, không cho ngày tương lai. Tuần bắt đầu thứ Hai. Tuần/tháng ở biên chỉ chứa dữ liệu trong khoảng lọc.

## Phạm vi độc lập

Feature nằm trong Application `Modules/Reporting`, Infrastructure `StatisticalReportService` và API `StatisticalReportsController`. Web có `features/reporting` và `pages/reports` riêng.

Chỉ bổ sung một đăng ký DI, hai route và hai mục menu vào code dùng chung. Không thay đổi controller/service dashboard, tài chính, booking, payment, hợp đồng, hỗ trợ, notification hoặc schema database. Entity `Report` cũ là báo cáo sự cố, không được dùng cho thống kê này. Không chỉnh Mobile/Python và không chỉnh env.

Service dùng truy vấn chỉ đọc và `AsNoTracking`; với PostgreSQL, các phần báo cáo nằm trong một transaction Repeatable Read để cùng nhìn một snapshot. Không chạy migration hoặc gọi workflow nghiệp vụ từ service báo cáo. Các query tổng hợp/nhóm thực hiện ở database; trend chỉ tải tối đa 366 dòng mỗi loại dữ liệu. Top xe tối đa 10; kết quả nhân viên được phân trang trên web.

## Cách tính

| Chỉ số | Nguồn và thời gian |
|---|---|
| Đơn mới / giá trị đơn mới | Booking.CreatedAt trong kỳ; giá trị là TotalAmount của mọi trạng thái, không phải doanh thu |
| Hoàn tất / hủy / từ chối và tỷ lệ | Trạng thái hiện tại của các đơn **tạo trong kỳ**; mẫu số là số đơn tạo trong kỳ |
| Hoàn tất trong kỳ | Mốc CreatedAt **đầu tiên** trong BookingStatusHistory có ToStatus=Completed của mỗi booking; không dùng UpdatedAt và không suy đoán khi thiếu lịch sử |
| Doanh thu | Tổng WalletTransaction.Amount với Type=PlatformFeeRevenue và Status=Completed, theo CreatedAt giao dịch; gồm phí hủy/phạt nếu được ghi nhận bởi workflow hiện có |
| Người dùng / xe mới | User.CreatedAt / Vehicle.CreatedAt trong kỳ |
| Ticket mới và các phân bố | SupportTicket.CreatedAt trong kỳ; trạng thái là trạng thái hiện tại |
| Ticket xử lý | Ticket hiện Resolved/Closed có ResolvedAt trong kỳ, kể cả được tạo trước kỳ |
| Thời gian xử lý trung bình | ResolvedAt - CreatedAt của ticket xử lý trong kỳ; bỏ mốc thời gian âm; null nếu không có mẫu hợp lệ |
| Tranh chấp mới | Dispute.CreatedAt trong kỳ |
| Tranh chấp xử lý | Hiện Resolved/Closed, ResolvedAt trong kỳ; dùng ClosedAt nếu thiếu ResolvedAt |
| Top xe | Đơn tạo trong kỳ, xếp số đơn hiện Completed giảm dần, giá trị các đơn đó, số đơn tạo và mã xe |
| Kết quả theo nhân viên | Theo AssignedStaffId **hiện tại**: ticket tạo trong kỳ được phân công, ticket xử lý trong kỳ, và backlog hiện tại mọi thời điểm; không suy đoán lịch sử người thực sự xử lý |
| Hiện trạng | Tất cả thời điểm: users, vehicles, bookings đang hoạt động, ticket còn mở/chưa phân công/khẩn cấp, tranh chấp chưa đóng |

Kỳ so sánh có cùng số ngày và nằm ngay trước kỳ đang chọn. Khi mẫu số kỳ trước bằng 0, web không tính phần trăm tăng trưởng. Hiện trạng và backlog không chịu bộ lọc ngày. Trạng thái cohort và phân công có thể thay đổi sau khi tải báo cáo.

## Xuất và giao diện

CSV chứa summary và kỳ trước, trend, các phân bố, top xe, nhân viên, hiện trạng và giải thích cách tính; không chứa email, số điện thoại, giấy tờ hoặc thông tin tài khoản ngân hàng. File có UTF-8 BOM để Excel đọc tiếng Việt. Các ô text được quote/escape và vô hiệu hóa công thức từ tên người/xe. Số âm vẫn được giữ dưới dạng số.

Web có bộ lọc ngày, preset 7/30 ngày, tháng này/tháng trước, nhóm ngày/tuần/tháng, đổi chỉ số biểu đồ, hai tab báo cáo, bảng chi tiết, phân trang/sắp xếp nhân viên, tải CSV, trạng thái tải/rỗng/lỗi/thử lại. Request cũ được hủy khi đổi bộ lọc. URL lưu bộ lọc đã áp dụng để chia sẻ/tải lại; quyền vẫn do JWT và route guard kiểm tra.

## Kiểm tra

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter FullyQualifiedName~StatisticalReportTests
```

Các test kiểm tra ngày UTC+7 và ranh giới inclusive/exclusive, validation, doanh thu ledger, kỳ trước, cohort vs sự kiện hoàn tất, chống đếm trùng hoàn tất, ticket cũ và ticket mở lại, phân bố/hiện trạng, nhóm tuần/tháng ở biên, dữ liệu rỗng, query chỉ đọc, CSV injection/Unicode và validation hai endpoint.

Kết quả kiểm tra khi triển khai: 18 test báo cáo đạt; truy vấn trên PostgreSQL thực tế chạy được cho ngày/tuần/tháng và tổng biểu đồ khớp summary. Kiểm tra HTTP với xác thực giả lập xác nhận Admin/Staff được truy cập, Customer/Owner bị chặn và anonymous nhận 401. Kiểm thử trình duyệt với dữ liệu giả lập kiểm tra bộ lọc, biểu đồ, tab/bàn phím, phân trang, CSV, lỗi/thử lại và dữ liệu rỗng. Toàn bộ suite có 361 test đạt và 3 test danh mục xe lỗi; cả 3 lỗi được xác nhận trên development gốc (bd0e685), ngoài phạm vi báo cáo.

Ở web:

```powershell
npm.cmd run check
npm.cmd run build
npm.cmd exec -- eslint src/features/reporting src/pages/reports/StatisticalReportsPage.tsx
```

Nếu API đang chạy bản cũ, dừng rồi chạy lại backend để nhận controller mới. Web Vite tự cập nhật menu/trang. Không cần migration cho feature này.

Giới hạn dữ liệu: sự kiện hoàn tất yêu cầu lịch sử booking; kết quả nhân viên là theo phân công hiện tại, vì dữ liệu chưa có lịch sử phân công. Header dùng chung có overflow ở viewport 390px trong bản hiện tại; nội dung báo cáo vừa viewport, bảng có vùng cuộn riêng. Header được giữ nguyên theo phạm vi yêu cầu.
