# Báo cáo và xử lý vi phạm trên web

## Phạm vi nghiệp vụ

Hồ sơ báo cáo vi phạm độc lập với báo cáo thống kê, ticket hỗ trợ và tranh chấp tài chính. Một lượt báo cáo là một phản ánh cần xác minh, không phải bằng chứng đã vi phạm. Không tự phạt theo số lượng báo cáo.

| Đối tượng | Ai được gửi | Kết luận / biện pháp |
|---|---|---|
| Tài khoản | Customer/Owner báo cáo tài khoản khác, trừ tài khoản Admin/Staff | Không đủ căn cứ; xác nhận; cảnh báo; Admin khóa tài khoản đang Active |
| Xe | Customer/Owner báo cáo tin xe Approved của người khác | Không đủ căn cứ; xác nhận; ẩn xe và giữ hạn chế đăng |
| Booking | Customer/Owner là một bên của booking | Không đủ căn cứ hoặc xác nhận hành vi vi phạm. Không tự thay đổi trạng thái booking, tiền cọc, thanh toán, hợp đồng hay hoàn tiền |

Nếu cần xử lý tiền/bồi thường, chuyển sang quy trình Tranh chấp. Nếu xác minh booking cho thấy một tài khoản hoặc tin xe cần xử lý thêm, cần hồ sơ riêng cho đúng đối tượng; không mặc định người có lỗi là chủ xe hay khách thuê.

## Luồng xử lý

1. Người dùng chọn Báo cáo trên trang hồ sơ, chi tiết xe hoặc booking. Chọn lý do phù hợp; mô tả 20–4000 ký tự; tối đa 5 ảnh JPG/PNG/WebP, mỗi ảnh tối đa 5 MB. API kiểm tra đuôi file và chữ ký định dạng trước khi tải lên Cloudinary.
2. Hồ sơ ở `Open` (Chờ tiếp nhận). Cùng người báo cáo và cùng đối tượng chỉ có một hồ sơ Open/InReview. Giới hạn gửi 10 hồ sơ trong 24 giờ được kiểm tra tại thời điểm tiếp nhận.
3. Admin/Staff Nhận xử lý → `InReview`. Người nhận được ghi chú, trả về hàng đợi hoặc kết luận. Admin có thể tiếp quản của người khác với lý do.
4. Kết luận yêu cầu nội dung công khai 20–2000 ký tự. `Rejected` = không đủ căn cứ; `Resolved` = đã xác nhận vi phạm. Ghi chú nội bộ không trả cho người báo cáo.
5. Kết quả được lưu cùng sự kiện, người thực hiện và thời điểm. Người báo cáo nhận thông báo trong app; tài khoản bị cảnh báo/khóa và chủ xe bị ẩn nhận thông báo về biện pháp. SignalR được phát sau commit; lỗi phát realtime không làm mất thông báo đã lưu.
6. Admin được mở lại hồ sơ đã đóng khi có lý do. Mở lại không hoàn tác biện pháp trước đó.

Không tự xử lý hồ sơ do mình gửi, hồ sơ về tài khoản/xe của mình hoặc booking mình tham gia. Mỗi thao tác phải gửi `Version` hiện tại; dữ liệu thay đổi trả 409 để tải lại. Giao dịch xử lý dùng Serializable trên cơ sở dữ liệu quan hệ, cùng concurrency token và unique index cho hồ sơ đang mở.

## Biện pháp và khôi phục

- **Khóa tài khoản:** chỉ Admin; tài khoản Active → Suspended; dùng dịch vụ thu hồi phiên hiện có. Kiểm tra trạng thái tài khoản tại xác thực JWT ngăn token cũ được dùng qua API khi tài khoản không Active, kể cả cache phiên cũ vẫn còn. Mở lại tài khoản đi qua trang quản lý người dùng hiện có và cần quyết định riêng.
- **Ẩn xe:** Approved → Hidden và đặt `Vehicles.moderation_hold_report_id` tham chiếu hồ sơ. Chủ xe không được bật lại; duyệt đăng, tìm kiếm công khai và đặt mới cũng chặn xe bị giữ. Giữ nguyên booking cũ.
- **Gỡ hạn chế đăng xe:** chỉ Admin, từ chính hồ sơ đã áp dụng biện pháp, kèm lý do gửi chủ xe. Xóa giữ hạn chế nhưng không tự đổi Hidden thành Approved; chủ xe/kiểm duyệt thực hiện bước đăng lại theo trạng thái xe. Lịch sử xử lý cũ giữ nguyên.
- Các đối tượng đang bị giữ không bị xóa hoặc hoàn tác chỉ vì hồ sơ được mở lại. Một hồ sơ khác không được gỡ giữ do hồ sơ này tạo.

## Đường dẫn giao diện

- Người gửi: `/my-violations` và `/my-violations/{id}`; menu Báo cáo vi phạm ở vai trò Customer/Owner.
- Admin: **Giám sát kiểm duyệt → Báo cáo vi phạm**, `/admin/violations`.
- Staff: **Giám sát kiểm duyệt → Báo cáo vi phạm**, `/staff/violations`.
- Thông báo cho nhân viên mở `/moderation/violations/{id}`; trang chọn đường dẫn quản lý đối tượng theo quyền Admin/Staff.
- Nút gửi đặt trên `/users/{id}`, `/vehicle/{id}`, trang chi tiết booking Customer/Owner và trang booking dùng chung.

## API

| Method | Endpoint | Quyền |
|---|---|---|
| GET | `/api/violation-reports/reasons` | Đã đăng nhập |
| GET | `/api/violation-reports/my` | Chỉ hồ sơ do mình gửi |
| GET | `/api/violation-reports/queue` | Admin/Staff |
| GET | `/api/violation-reports/{id}` | Người gửi hoặc Admin/Staff |
| POST | `/api/violation-reports` | Customer/Owner, không là Admin/Staff |
| POST | `/api/violation-reports/evidence` | Customer/Owner |
| POST | `/api/violation-reports/{id}/actions` | Admin/Staff; service kiểm tra trạng thái, người phụ trách, biện pháp và xung đột lợi ích |

Danh sách có phân trang, lọc loại đối tượng, trạng thái, hồ sơ tôi phụ trách/chưa nhận và tìm theo tên/mã đối tượng. Snapshot tại lúc gửi chỉ hiện cho nhân viên; người gửi chỉ xem được nội dung và lịch sử công khai của chính mình.

## Migration và triển khai

Hai migration mới: `AddViolationReports` tạo hồ sơ/sự kiện và `EnforceViolationVehicleHold` thêm giữ hạn chế trên xe. Đã tạo offline và không thay đổi schema cũ của `Reports`.

Không chạy ứng dụng mới lên database chung trước khi thống nhất thời điểm áp dụng: startup dự án hiện tự chạy migration. Không tự áp dụng lên database chung trong lần triển khai code này. Nên dùng database phát triển riêng khi kiểm thử các thao tác khóa tài khoản/ẩn xe.

Sau khi cấu hình `DB_CONNECTION` tới database phát triển riêng, có thể áp dụng migration bằng lệnh sẵn có của dự án (từ thư mục Backend):

```powershell
dotnet ef database update --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Api
```

## Kiểm thử thủ công

1. Dùng một tài khoản Customer và một tài khoản Admin/Staff khác trong môi trường phát triển. Mở hai trình duyệt hoặc một cửa sổ riêng tư để không ghi đè phiên.
2. Customer vào hồ sơ tài khoản khác → Báo cáo tài khoản; nhập lý do, mô tả và ảnh → Gửi. Theo dõi ở Báo cáo vi phạm của tôi. Gửi lại khi hồ sơ còn mở phải bị chặn.
3. Staff mở hàng đợi → lọc Tài khoản → Nhận xử lý → thêm ghi chú nội bộ. Kiểm tra Customer không thấy ghi chú đó.
4. Thử kết luận Không đủ căn cứ hoặc Cảnh báo. Customer nhận kết quả. Muốn kiểm tra khóa, Admin tiếp quản với lý do và chọn Khóa tài khoản test; tài khoản đó không truy cập API được bằng phiên cũ. Chỉ dùng tài khoản dành cho kiểm thử.
5. Báo cáo tin xe của tài khoản khác. Staff nhận và ẩn tin xe. Xe không còn công khai; chủ xe không được bật lại; booking cũ giữ nguyên. Admin gỡ giữ có lý do; xe không tự đăng lại.
6. Báo cáo một booking mà Customer/Owner tham gia. Staff nhận và xác nhận vi phạm; so sánh trạng thái booking, hợp đồng, cọc và thanh toán trước/sau, các giá trị không được tự thay đổi.
7. Mở cùng hồ sơ ở hai phiên nhân viên; sau khi một người nhận/đổi hồ sơ, người kia dùng dữ liệu cũ phải nhận 409 và tải lại, không ghi đè.

## Kiểm chứng tự động

Backend dùng SQLite tạm trong bộ nhớ và TestServer, không đọc `.env`, không chạy startup thật, không gửi thông báo/ảnh tới dịch vụ thật. Bao phủ quyền, cách ly hồ sơ, trạng thái, chống trùng, phiên bản cũ, rollback khi thu hồi phiên lỗi, biện pháp đúng loại, giữ/gỡ giữ xe, không đổi tiền booking và kiểm tra trạng thái tài khoản.

Frontend Playwright mô phỏng API và SignalR để kiểm tra luồng trên desktop/mobile viewport; không thay thế kiểm thử tích hợp với PostgreSQL/Cloudinary thật. Khi chạy thủ công cần Backend đã có hai migration và dịch vụ phụ trợ được cấu hình.

Test giả lập PIN trong `ContractServiceTests` được bổ sung phương thức interface còn thiếu của development để bộ test biên dịch; không đổi nghiệp vụ PIN.
