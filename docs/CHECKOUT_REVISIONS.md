# Sửa biên bản và điều chỉnh phụ phí checkout

## Hành vi

- Biên bản checkout có Version, lịch sử bất biến theo từng phiên bản và bản chụp giờ bàn giao, kilomet, nhiên liệu, hư hỏng, phụ phí, liên kết PDF/chữ ký. Bản gốc được lưu khi tạo; migration tạo bản chụp dữ liệu checkout cũ đang có.
- Chủ xe sửa bằng `PATCH /api/bookings/{id}/check-out`, gửi ExpectedVersion, Reason, ActualReturnAt, OdometerKm, FuelLevel, DamageNoted, DamageDescription. Chỉ khi Returning, chưa xác nhận và không có tranh chấp mở. Ảnh gốc được giữ; sửa ảnh cần bổ sung bằng chứng qua tranh chấp.
- Sửa biên bản tính lại phụ phí theo điều khoản đã lưu. Phí cũ chuyển Cancelled để giữ lịch sử; phí mới PendingConfirmation. Chưa trừ tiền. PDF/chữ ký của bản hiện tại bị xóa liên kết để không hiển thị bản cũ như đã ký nội dung mới; liên kết cũ còn trong snapshot lịch sử.
- Khách xác nhận phải gửi ExpectedVersion. Phiên bản cũ bị từ chối và frontend tải lại dữ liệu để khách kiểm tra. Client cũ không gửi body chỉ xác nhận được bản 1, không thể bỏ qua thay đổi sau sửa.
- Kiểm tra kilomet không âm; nếu lúc nhận đã có kilomet thì checkout phải ghi kilomet không thấp hơn giá trị đó. Ghi nhận hư hỏng phải có mô tả. Giờ bàn giao nằm giữa giờ bắt đầu thuê và hiện tại.

## Quyết định tranh chấp

- Request xử lý có CheckoutAdjustment: ExpectedVersion, FinalLateReturnFee (bắt buộc, số nguyên VND không âm), ActualReturnAt (tùy chọn). Nhập 0 để miễn phạt. Kiểm tra phiên bản, thời gian và giới hạn phí trước khi ra quyết định.
- Quyết định nhân viên chỉ áp dụng khi cả hai bên chấp nhận và hồ sơ Resolved. Admin có thể ra quyết định có hiệu lực ngay theo quyền hiện tại. CheckoutAdjustmentAppliedAt đánh dấu đã áp dụng; lặp xác nhận không hoàn tiền thêm hoặc tạo phiên bản thêm.
- Client cũ xử lý LateReturn bằng NoCompensation và không gửi CheckoutAdjustment được hiểu là miễn phí trả trễ. Client mới luôn có trường cuối cùng rõ ràng để chọn miễn, giảm hoặc giữ phí.
- Phí mới thay phí cũ. Nếu đã thu vượt mức cuối cùng, chuyển đúng chênh lệch từ ví chủ sang ví khách với khóa chống trùng theo dispute/version. Không lấy escrow. Nếu ví chủ không đủ hoàn thì không chốt điều chỉnh, báo cần bổ sung tiền; không ghi nhận hoàn giả.
- Phần đã trả sau điều chỉnh ghi Charged; phần còn thiếu ghi PendingConfirmation nếu đang Returning, hoặc Unpaid nếu khách đã xác nhận trả xe. Không thu lại phần đã trả. Toàn bộ thay đổi, lịch sử và tiền nằm trong transaction của booking/tranh chấp.
- Khi chọn điều chỉnh phụ phí checkout, không nhập thêm khoản bồi thường trong cùng quyết định để tránh ghi trùng chênh lệch. Nghĩa vụ bồi thường độc lập tiếp tục theo nghiệp vụ tranh chấp riêng.
- Biên bản và booking có token chống ghi từ dữ liệu cũ. Dispute.UpdatedAt là concurrency token để không mất một bên chấp nhận khi hai yêu cầu chạy đồng thời.

## Hiển thị và triển khai

- Màn hình chủ xe có sửa và xem lịch sử; màn hình khách và booking chung có lịch sử. Màn hình tranh chấp hiển thị số phí cuối cùng và đã/chưa áp dụng.
- Booking detail và danh sách có OutstandingSurchargeAmount, tổng phí Unpaid. Các trang chi tiết hiển thị “Chuyến đi hoàn tất — còn phụ phí chưa thanh toán” khi Completed vẫn còn khoản chưa thu.
- Migration `20261007062635_HardenCheckoutRevisions` sau `HardenCheckoutReturnTime`: report version mặc định 1 cho dữ liệu cũ, bảng lịch sử, cột JSON quyết định và mốc áp dụng. SQL review: [checkout-revisions-migration.sql](checkout-revisions-migration.sql).
- Chưa áp dụng lên DB đang chạy. Triển khai đồng bộ API/frontend, migration trước, dừng worker/API cũ trong lúc chuyển phiên bản. Kiểm tra tích hợp PostgreSQL đối với sửa/xác nhận đồng thời và hoàn tiền bị lỗi giữa transaction; test InMemory không chứng minh rollback PostgreSQL.

## Kiểm chứng trong workspace

- 102 test backend liên quan checkout, tranh chấp, ví và cập nhật đồng thời đạt. Bổ sung 14 test cho sửa biên bản, hoàn phí, quyết định chờ chấp nhận và xung đột cập nhật.
- Toàn bộ backend: 737 đạt, 19 bỏ qua, 4 lỗi nền trước đó về danh mục xe và múi giờ lịch thuê; không có lỗi mới.
- Hai test giao diện Chrome đạt: sửa biên bản gửi ExpectedVersion và hiện lịch sử bản mới; Completed hiện rõ phụ phí còn nợ. Lệnh: `npx playwright test --config=playwright.checkout.config.ts --reporter=line`.
- Build backend và `npm run check` đạt. EF xác nhận model khớp migration; SQL đã sinh offline, chưa chạy trên DB thật.
