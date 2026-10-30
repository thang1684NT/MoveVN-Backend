# Thống kê chi tiết từng xe

## Truy cập

- Admin: **Báo cáo thống kê → Thống kê từng xe**, `/admin/reports/vehicle-details`.
- Staff có quyền báo cáo dùng `/staff/reports/vehicle-details`.
- Chủ xe web: **Thống kê đội xe**, `/owner/statistics`.
- Chủ xe mobile: **Tổng quan**, chọn xe hoặc bấm **Xem thống kê chi tiết**.

Chọn khoảng ngày rồi chọn một xe tại bộ lọc hoặc bấm **Chi tiết** trong bảng. Màn hình riêng hiển thị số liệu của xe, lịch sử đặt xe và danh sách tranh chấp. Hai danh sách phân trang độc lập. Trên web có liên kết đến đơn thuê và hồ sơ tranh chấp; mobile mở hồ sơ tranh chấp và chuyển đến chi tiết đơn thuê.

## Nghiệp vụ

- Chủ xe chỉ đọc xe hiện thuộc đội xe của mình và booking có `OwnerId` của chính tài khoản. Truy cập xe của người khác trả 404. Admin/Staff xem toàn hệ thống qua endpoint được phân quyền riêng; client không được tự chuyển phạm vi bằng tham số `ownerId`.
- **Tranh chấp trong kỳ**: hồ sơ có `CreatedAt` trong `[đầu kỳ, đầu ngày sau ngày cuối kỳ)`, nối qua booking tới xe. Tính cả hồ sơ phạt nguội và hiển thị loại hồ sơ trong danh sách.
- **Đang xử lý / đã xử lý**: trạng thái hiện tại của chính nhóm hồ sơ được tạo trong kỳ; `Resolved` là đã xử lý. Không hiểu đây là số lần đóng hồ sơ diễn ra trong kỳ.
- **Tranh chấp lũy kế đến cuối kỳ**: hồ sơ được tạo trước cuối kỳ, gồm cả hồ sơ cũ ngoài kỳ.
- Nhiều hồ sơ có thể liên quan cùng booking. **Số chuyến có tranh chấp** dùng booking không trùng; không lấy số hồ sơ chia tổng đơn để suy ra tỷ lệ.
- Lịch sử đặt xe lọc theo ngày tạo yêu cầu, bao gồm các trạng thái chờ, hủy và từ chối. Số chuyến hoàn tất vẫn tính theo ngày hoàn tất; vì vậy có thể khác số đơn hoàn tất trong danh sách tạo mới.
- Thu nhập chủ xe chỉ gồm `BookingEarning`, `SponsorSubsidy`, `BookingEarningReversal` đã `Completed` tại đúng ví chủ xe của booking.
- Phí nền tảng chỉ gồm `PlatformFeeRevenue` đã `Completed`, thống kê theo thời điểm giao dịch và tách khỏi thu nhập chủ xe. Không suy doanh thu từ tiền cọc, tổng tiền booking hoặc tỷ lệ phí dự kiến.
- Giữ cách tính ngày lịch Việt Nam UTC+7, ngày trả đúng 00:00 không chiếm thêm ngày và không đếm trùng ngày thuê.
- Excel xuất đầy đủ xe sau lọc, không giới hạn trang đang mở; bổ sung các cột tranh chấp và phí nền tảng. Excel là thống kê theo xe, không phải bản xuất toàn bộ hồ sơ tranh chấp.

## API và cấu trúc

- `GET /api/owner/analytics` và `/export`: Owner, lấy tài khoản từ phiên đăng nhập.
- `GET /api/admin/vehicle-analytics` và `/export`: Admin/Staff, phạm vi hệ thống.
- Các bộ lọc cũ giữ nguyên. Thêm sort `disputes`, `platformRevenue` và `bookingPage`, `disputePage` (1–100000). Chi tiết đơn/hồ sơ chỉ trả khi có `vehicleId`; tối đa 50 mục mỗi danh sách.
- `Application/Modules/Owner/Analytics/DTOs`, `Interfaces`, `Services`: hợp đồng dữ liệu, interface, kiểm tra bộ lọc và tính nghiệp vụ.
- `Infrastructure/Persistence/Repositories/OwnerAnalyticsRepository`: truy vấn EF và snapshot đọc nhất quán; không đưa `IQueryable` hoặc `AppDbContext` vào service Application.
- `Infrastructure/Services/OwnerAnalyticsWorkbookWriter`: tạo Excel sau khi tổng hợp; Application chỉ phụ thuộc interface.
- Không thay đổi schema hoặc dữ liệu hiện có, không cần migration mới cho lần bổ sung này.

## Kiểm tra

Backend chạy riêng, không khởi động API và không dùng database ứng dụng:

```powershell
dotnet test tests/MoveVN.Tests --output "$env:TEMP/MoveVN-vehicle-analytics" --filter FullyQualifiedName~OwnerAnalyticsTests
```

Mobile:

```powershell
npx.cmd vitest run tests/ownerAnalyticsScreen.test.ts
```

Kiểm tra thủ công sau khi khởi động lại backend với code mới:

1. Dùng hai chủ xe có xe khác nhau, chọn cùng khoảng ngày; mỗi người chỉ thấy xe và hồ sơ của mình.
2. Tạo hồ sơ đúng nghiệp vụ qua đơn thuê, kiểm tra số tạo mới, đang xử lý, đã xử lý và liên kết mở hồ sơ.
3. Chọn kỳ không có tranh chấp mới: số trong kỳ bằng 0, lũy kế vẫn có thể lớn hơn 0.
4. Admin chọn lần lượt xe của hai chủ xe; kiểm tra đơn thuê và tranh chấp thay đổi đúng xe. Thử xe không phát sinh đơn/hồ sơ vẫn hiển thị số 0.
5. Chuyển trang hồ sơ không đổi trang đơn thuê; đổi xe hoặc kỳ đưa hai trang chi tiết về 1.
6. Xuất Excel, đối chiếu từng xe với màn hình và xác nhận thu nhập chủ xe không cộng phí nền tảng.

Giao diện chưa được chạy kiểm tra trực tiếp; cần thực hiện các bước trên trên web và điện thoại.

Kết quả kiểm tra mã: 31 kiểm thử backend và 8 kiểm thử màn hình mobile đạt; TypeScript web đạt. TypeScript toàn bộ mobile vẫn bị chặn bởi các gói GPS/push chưa có trong node_modules (`expo-location`, `expo-device`, `expo-crypto`, `expo-notifications`) và fixture `userProfile.test.ts` cũ thiếu trường thống kê đánh giá; không có lỗi TypeScript được báo ở module thống kê mới.
