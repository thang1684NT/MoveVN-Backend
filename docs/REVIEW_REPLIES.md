# Phản hồi đánh giá sau chuyến thuê

Chủ xe phản hồi đánh giá của khách thuê dành cho mình; khách thuê phản hồi đánh giá của chủ xe dành cho mình. Mỗi đánh giá có một phản hồi chính thức, có thể chỉnh sửa. Phản hồi không tạo đánh giá mới và không thay đổi điểm sao.

## API và quyền

`PUT /api/reviews/{reviewId}/reply` yêu cầu đăng nhập với vai trò Customer hoặc Owner. Backend lấy người trả lời từ phiên đăng nhập; không nhận danh tính từ request.

```json
{ "comment": "Cảm ơn bạn đã sử dụng dịch vụ!" }
```

Khi sửa, gửi `version` của phản hồi đang hiển thị:

```json
{ "comment": "Cảm ơn bạn, hẹn gặp lại!", "version": 1 }
```

- Chỉ `RevieweeId` mới có quyền phản hồi, và phải là đúng đối tác của người đánh giá trong booking đã Completed. Admin/Staff không có quyền thay người dùng trả lời.
- Nội dung sau khi bỏ khoảng trắng đầu/cuối dài 1–1000 ký tự, lưu và hiển thị dưới dạng văn bản.
- Một unique index giới hạn một phản hồi cho mỗi đánh giá. Kiểm tra version và concurrency token ngăn tab cũ ghi đè; xung đột trả về HTTP 409 với mã `REVIEW_REPLY_CONFLICT`.
- Người ngoài bị trả HTTP 403; đánh giá không tồn tại trả 404. Đánh giá bị ẩn không được trả lời và không xuất hiện cùng phản hồi trong các API đọc công khai.
- Các API xem đánh giá theo booking/xe và hồ sơ công khai trả thêm `reply` (nullable), gồm danh tính công khai, nội dung, thời điểm tạo/sửa và version. Hồ sơ công khai vẫn giới hạn danh sách ở 20 đánh giá gần nhất theo hành vi có sẵn.

Người đã viết đánh giá nhận thông báo trong app, có dấu tiếng Việt, dẫn đến `/booking/{bookingId}`. Deduplication key `review-reply:{reviewId}` tránh thông báo trùng khi sửa hoặc gửi lại. Nếu dịch vụ thông báo lỗi, phản hồi vẫn được lưu thành công và lỗi được ghi log; lần lưu tiếp theo thử tạo lại thông báo. Chưa có hàng đợi tự động gửi lại thông báo riêng cho tính năng này.

## Cơ sở dữ liệu và chạy thử

Migration: `20261024032237_AddReviewReplies`. Tạo bảng `ReviewReplies`, unique index theo review, foreign key đến Review/User và cột version. Không chỉnh dữ liệu đánh giá hoặc booking cũ.

Migration đã được kiểm tra model và SQL ở chế độ offline; chưa áp dụng vào database ứng dụng. Dùng quy trình migration của môi trường đang chạy trước khi test tính năng. Nếu chạy EF CLI ở máy phát triển, từ thư mục backend:

```powershell
Push-Location src/MoveVN.Infrastructure
dotnet ef database update --project . --startup-project ../MoveVN.Api
Pop-Location
```

Lệnh cập nhật tất cả migration chưa áp dụng; kiểm tra môi trường kết nối trước khi thực hiện. Auto-migrate không mặc định bật. Khởi động lại API để nạp code mới.

1. Mở booking Completed có đánh giá hai chiều; đăng nhập chủ xe và phản hồi đánh giá khách đã gửi.
2. Đăng nhập khách: xem phản hồi, mở thông báo và phản hồi đánh giá chủ xe dành cho mình.
3. Xem trang xe/hồ sơ công khai: thấy nội dung phản hồi; người ngoài không có nút sửa/gửi.
4. Sửa phản hồi và tải lại; chỉ còn một bản phản hồi, điểm sao không đổi. Mở hai tab và sửa lần lượt để kiểm tra xung đột version.

Kiểm thử độc lập với API đang chạy:

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --artifacts-path "$env:TEMP\movevn-review-complete" --filter "FullyQualifiedName~ReviewReplyTests|FullyQualifiedName~PublicUserProfileServiceTests|FullyQualifiedName~BookingRepositoryReviewStatsTests|FullyQualifiedName~ChatSendMessageTests"
```

Kết quả: 65 kiểm thử liên quan đạt. Bao gồm quyền ở HTTP/service, giới hạn nội dung, cập nhật version, đọc lại qua repository/hồ sơ, hidden review, lỗi thông báo, SQL migration offline, unique/FK với SQLite và token đồng thời. Chưa chạy luồng đầu-cuối với PostgreSQL/SignalR của môi trường ứng dụng.
