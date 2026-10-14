# Nâng cấp chat booking trên web

## Chức năng

- Gửi JPG/PNG/WebP, tối đa 4 ảnh mỗi tin nhắn và 5 MB mỗi ảnh; có thể kèm nội dung hoặc chỉ gửi ảnh.
- Chọn ảnh bằng nút đính kèm, dán ảnh từ clipboard hoặc kéo thả vào vùng soạn tin; xem trước và bỏ ảnh trước khi gửi.
- Trả lời một tin nhắn trong cùng phòng, hiển thị người gửi và nội dung trích dẫn; mở lại tin nhắn gốc kể cả tin cũ chưa tải.
- Tìm trong toàn bộ lịch sử của phòng theo nội dung/tên ảnh, hỗ trợ tiếng Việt không dấu, phân trang theo số.
- Thư viện ảnh theo booking, phân trang, xem ảnh lớn và tải ảnh về.
- Nháp văn bản, ảnh và tin đang trả lời được giữ riêng theo phòng trong phiên trang; nháp không lưu qua reload.
- Gửi lỗi giữ lại nội dung/ảnh để thử lại. Client gửi cùng `clientMessageId` cho cùng một lần thử lại; server không lưu/nhắc lại một tin đã nhận.
- Widget chat tại trang chủ hiển thị liên kết tới ảnh và nội dung trích dẫn; các thao tác đầy đủ nằm ở trang `/chat`.

## Backend và lưu trữ

Chat tiếp tục dùng MongoDB `ChatRooms`/`ChatMessages`. Không thêm EF migration hay thay đổi bảng SQL nghiệp vụ khác.

Metadata đính kèm và `ReplyTo` dùng các trường sẵn có; bổ sung PublicId, kích thước ảnh và khóa chống gửi trùng. Endpoint văn bản cũ vẫn nhận `{content}` như trước, các trường mới là tùy chọn.

Ảnh được upload vào Cloudinary với delivery type `authenticated`, dùng các thiết lập `CLOUDINARY_CLOUD_NAME`, `CLOUDINARY_API_KEY`, `CLOUDINARY_API_SECRET` sẵn có. Upload/đọc ảnh dùng service riêng, không đổi cách lưu ảnh xe, avatar hay giấy tờ.

URL Cloudinary có chữ ký chỉ được dùng ở server; DTO trả URL API của ứng dụng. Browser tải blob bằng token đăng nhập. Mỗi lần tải ảnh, server kiểm tra quyền tham gia phòng và tin nhắn vẫn tồn tại; API đặt `private, no-store` và `nosniff`. PublicId không nằm trong DTO trả về.

Upload được kiểm tra loại/dung lượng/chữ ký tệp trước khi gọi provider; Cloudinary giải mã ảnh và service kiểm tra kích thước nhận được. Tối đa 12.000 px mỗi chiều và 40 megapixel. Nếu một ảnh hoặc việc lưu tin thất bại trước khi tin được lưu, những ảnh đã upload trong yêu cầu được yêu cầu xóa; nếu xóa thất bại, log ghi lại để xử lý.

Khi backend khởi động, MongoIndexInitializer tạo thêm unique partial index `chat_message_client_key` trên RoomId + SenderId + ClientMessageId. Tin nhắn cũ không có khóa này không bị ràng buộc. Giữ nguyên TTL tin nhắn hiện tại; tính năng này không thêm tác vụ tự dọn ảnh Cloudinary khi Mongo TTL xóa tin, nên việc dọn tài nguyên lưu lâu dài cần được vận hành riêng.

## API

| API | Công dụng |
| --- | --- |
| `POST /api/chats/rooms/{roomId}/messages` | Văn bản, tùy chọn `replyToId`, `clientMessageId` |
| `POST /api/chats/rooms/{roomId}/messages/images` | Multipart: files, content, replyToId, clientMessageId |
| `GET /api/chats/rooms/{roomId}/messages/search?keyword=...&page=1&pageSize=20` | Tìm lịch sử trong phòng |
| `GET /api/chats/rooms/{roomId}/messages/{messageId}` | Xem tin gốc hoặc chi tiết kết quả tìm kiếm |
| `GET /api/chats/rooms/{roomId}/images?page=1&pageSize=12` | Danh sách tin có ảnh trong phòng |
| `GET /api/chats/rooms/{roomId}/messages/{messageId}/attachments/{index}` | Tải ảnh có kiểm tra quyền |

Quyền truy cập vẫn dựa trên người tham gia phòng. Có quyền Admin/Staff không tự động cấp quyền đọc một cuộc trò chuyện khác. Tin nhắn được trả lời phải thuộc đúng phòng và chưa bị xóa.

## Kiểm tra

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter "FullyQualifiedName~ChatSendMessageTests|FullyQualifiedName~ChatRealtimeDispatcherTests"
```

Frontend:

```powershell
npm.cmd run check
npm.cmd run build
node --test tests/chatState.test.mjs
npx.cmd eslint src/features/chat src/pages/chat/ChatPage.tsx src/components/chat/HomeChatWidget.tsx
```

Với frontend dev server đã chạy:

```powershell
$env:PLAYWRIGHT_CHANNEL = "chrome"
npx.cmd playwright test chat.spec.ts --workers=2
```

Backend test dùng repository/storage giả; Playwright dùng API/SignalR fixture, không gửi tin hoặc upload ảnh vào dữ liệu chung. Chúng kiểm tra quyền, validate, cleanup upload lỗi, retry chống trùng, trích dẫn, tìm tin cũ, phân trang, gửi ảnh, nháp theo phòng, giao diện desktop/mobile và hồi quy chat cũ.

## Thử thủ công

1. Chạy backend và frontend cùng nhánh `feature/de180783-booking-chat-upgrade`; backend cần cấu hình MongoDB và Cloudinary hợp lệ.
2. Đăng nhập khách thuê và chủ xe bằng hai phiên trình duyệt; mở cùng booking → Nhắn tin.
3. Gửi tin văn bản như trước. Chọn Trả lời, nhập nội dung mới và gửi; phía nhận thấy đúng trích dẫn.
4. Chọn 1–4 ảnh thật, thêm nội dung hoặc để trống, gửi và kiểm tra phía nhận. Mở ảnh lớn, tải ảnh, mở thư viện ảnh.
5. Gõ từ khóa có trong tin cũ chưa tải, kiểm tra kết quả và trang 1/2/3; chọn kết quả rồi trả lời.
6. Soạn ảnh/trích dẫn ở phòng A, chuyển B rồi quay lại: nháp A vẫn đúng và không xuất hiện trong B.
7. Khi gửi lỗi, nháp không mất; thử lại không tạo thêm bản sao cho cùng mã yêu cầu.
8. Một tài khoản không tham gia phòng không được gọi API tìm kiếm/thư viện/tải ảnh; link API ảnh cũng không đọc được khi chưa đăng nhập.
9. Ảnh JPG/PNG/WebP đúng định dạng được chấp nhận; SVG/GIF, file rỗng, ảnh trên 5 MB hoặc hơn 4 ảnh bị từ chối.

Chưa thực hiện upload thật tới Cloudinary hoặc kiểm thử cùng MongoDB chung trong lượt triển khai này. Cần thử luồng thủ công trên môi trường test trước khi phát hành.
