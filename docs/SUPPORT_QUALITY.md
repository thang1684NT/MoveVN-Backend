# Theo dõi chất lượng hỗ trợ

Module dành cho Admin/Staff tại **Hỗ trợ → Chất lượng hỗ trợ**:

- Admin: `/admin/support-tickets/quality`.
- Staff: `/staff/support-tickets/quality`.
- Khách hàng xem thời hạn và gửi đánh giá ngay trong chi tiết ticket của mình.

## Phạm vi

- Theo dõi hai thời hạn riêng: phản hồi đầu tiên của nhân viên và giải quyết ticket.
- Lọc ticket còn thời gian, sắp đến hạn, quá hạn, đã kết thúc; tìm kiếm; phân trang bằng số.
- Admin cấu hình thời hạn theo ưu tiên, xem toàn bộ nền tảng và lọc nhân viên/chưa phân công. Staff chỉ xem hàng đợi được giao và số liệu công việc của mình.
- Nhắc trước hạn, báo quá hạn cho nhân viên phụ trách và Admin; có hàng đợi lưu database, chống gửi trùng và thử lại khi lỗi.
- Khách hàng đánh giá 1–5 sao, nhận xét tối đa 1.000 ký tự sau khi ticket được giải quyết/đóng. Mỗi đợt xử lý chỉ có một đánh giá, không sửa đánh giá đã gửi.
- Báo cáo thời gian phản hồi/xử lý, tỷ lệ đúng hạn, đánh giá, hiệu suất nhân viên và biểu đồ có số liệu khi rê chuột hoặc chọn bằng bàn phím/chạm.

Không sửa cơ chế AI, booking, tài chính, chat hay xác thực. Chỉ tích hợp ghi nhận vào service ticket hiện có; không tạo thêm mục sidebar.

## Quy tắc dữ liệu

### Thời hạn và đợt xử lý

Thời gian tính liên tục **24/7**, không loại trừ cuối tuần; lưu UTC, hiển thị/lọc ngày theo Việt Nam (UTC+7). Thời hạn giải quyết tính từ đầu đợt, không tính lại từ lúc nhân viên phản hồi. Trả lời đúng thời điểm hạn vẫn là đúng hạn; sau thời điểm hạn mới là quá hạn.

Mỗi đợt lưu bản chốt cấu hình khi bắt đầu. Sửa cấu hình không dời hạn các đợt đã ghi nhận. Khi ticket từ `Resolved`/`Closed` được mở lại qua luồng hiện có, tạo đợt mới và giữ lịch sử đợt cũ. Việc chuyển `Resolved → Closed` không tạo đợt mới hay thay kết quả cũ. Quyền và hạn chế mở lại của ticket AI vẫn tuân theo cơ chế AI hiện có.

Chỉ tin nhắn được gửi bởi Admin/Staff qua luồng trả lời ticket mới ghi nhận phản hồi đầu tiên. Tin của khách hàng, tóm tắt bàn giao từ AI và phản hồi AI không được tính. Những câu trả lời tiếp theo không thay người/thời điểm phản hồi đầu tiên. Đợt kết thúc mà chưa có trả lời của nhân viên được ghi rõ **Kết thúc chưa phản hồi** và không đạt chỉ tiêu phản hồi.

### Ticket cũ và bật/tắt cấu hình

Migration đặt mốc kích hoạt theo thời gian database lúc triển khai. Ticket tạo trước mốc đó không bị bổ sung số liệu giả hoặc hàng loạt báo quá hạn. Chi tiết ticket và báo cáo ghi rõ dữ liệu chưa được theo dõi. Nếu một ticket cũ được mở lại sau triển khai, đợt mới bắt đầu theo thời điểm mở lại.

Tắt **Nhận ticket mới** chỉ dừng ghi nhận ticket mới của mức ưu tiên đó. Các ticket đã có đợt vẫn được theo dõi, kể cả mở lại. Bật lại thiết lập mốc nhận mới; ticket tạo trong thời gian tắt tiếp tục không được ghi nhận hồi tố. Khách hàng vẫn có thể đánh giá ticket cũ đã kết thúc, lưu dưới đợt `0`; đánh giá này xuất hiện ở chi tiết nhưng không được trộn vào báo cáo hiệu suất các đợt có đo thời hạn.

### Báo cáo

Khoảng ngày chọn **các đợt bắt đầu trong kỳ**. Số liệu phản hồi, giải quyết, đánh giá là kết quả của những đợt đó tính tới thời điểm mở báo cáo, kể cả kết quả diễn ra sau ngày cuối kỳ. Trong biểu đồ, cột bắt đầu đếm theo ngày bắt đầu, cột giải quyết đếm theo ngày giải quyết thực tế của các đợt đã chọn. Giải quyết ngoài kỳ vẫn tính ở chỉ số tổng hợp nhưng không xuất hiện trên cột ngày trong kỳ. Biểu đồ này không bao gồm đợt bắt đầu trước kỳ rồi mới giải quyết trong kỳ. Tối đa 366 ngày/kỳ, 50.000 đợt/kỳ; cần thu hẹp bộ lọc nếu vượt giới hạn.

- Tỷ lệ phản hồi đúng hạn = số đợt đã phản hồi đúng hạn / số đợt đã phản hồi, đã quá hạn phản hồi hoặc kết thúc chưa phản hồi.
- Tỷ lệ giải quyết đúng hạn = số đợt đã giải quyết đúng hạn / số đợt đã giải quyết hoặc đã quá hạn giải quyết.
- Đợt còn thời gian chưa có kết quả không được tính là đạt hoặc trượt trong mẫu số.
- Thời gian trung bình chỉ tính các đợt đã có hành động tương ứng. Chưa có dữ liệu hiển thị `—`, không phải `0%`/`100%`.
- Phản hồi gắn với người trả lời đầu tiên; giải quyết và đánh giá gắn với người thực sự kết thúc đợt. Không chuyển thành tích lịch sử cho người đang được phân công sau đó.
- Staff không thể đổi `staffId` ở API để xem báo cáo người khác. Admin có thể xem toàn bộ hoặc từng nhân viên.

### Nhắc hạn

Worker kiểm tra mỗi 30 giây khi backend đang chạy; giao diện làm mới định kỳ 30 giây. Thông báo có thể xuất hiện sau khi qua ngưỡng khoảng một chu kỳ quét, lâu hơn nếu backend tắt hoặc hàng đợi lớn.

- Sắp đến hạn: báo nhân viên đang phụ trách; nếu chưa có người hợp lệ, báo Admin đang hoạt động.
- Quá hạn: báo người phụ trách và các Admin đang hoạt động.
- Mỗi đợt + loại ngưỡng (phản hồi/giải quyết × sắp hạn/quá hạn) + người nhận có tối đa một bản ghi nhắc. Không nhắc lặp mỗi 30 giây.
- Lời nhắc chưa gửi được kiểm tra lại trước khi gửi; hủy nếu ticket đã kết thúc, ngưỡng không còn phù hợp, chuyển người phụ trách hoặc đã có đợt mới.
- Gửi lỗi được thử lại với thời gian chờ tăng dần, tối đa 60 phút. Khóa xử lý, khóa duy nhất và khóa chống trùng của NotificationService bảo vệ khi nhiều backend cùng chạy.
- Chỉ tạo thông báo trong ứng dụng, không tự gửi email/SMS.

## Cấu hình mặc định

| Ưu tiên | Phản hồi | Giải quyết | Nhắc trước hạn |
|---|---:|---:|---:|
| Khẩn cấp (`Urgent`) | 30 phút | 120 phút | 10 phút |
| Cao (`High`) | 60 phút | 240 phút | 15 phút |
| Bình thường (`Normal`) | 120 phút | 1.440 phút | 30 phút |
| Thấp (`Low`) | 480 phút | 2.880 phút | 60 phút |

Các giá trị phải là số nguyên: phản hồi từ 1 đến 43.200 phút, giải quyết không ngắn hơn phản hồi và không vượt 43.200 phút, nhắc từ 1 phút đến hạn phản hồi. Sửa cùng lúc bởi hai Admin được kiểm tra bằng `Version`; người dùng cấu hình cũ nhận lỗi `409` và phải tải lại.

## Chạy trên máy và triển khai

Backend và frontend cần cùng dùng nhánh `feature/de180783-support-quality`. Nhánh này nối tiếp `feature/de180783-report-center`; khi tạo PR, cần tính tới PR xuất/lưu báo cáo chưa merge để tránh lẫn thay đổi của hai chức năng.

Backend đã có cơ chế áp dụng migration lúc khởi động. **Khởi động lại backend bằng mã mới** sẽ chạy migration `20261009085620_AddSupportQuality` trên database được cấu hình trong môi trường. Worker chạy sau bước khởi tạo database. Frontend cần tải lại trang khi Vite đã nhận mã mới.

Migration chỉ thêm bốn bảng, khóa ngoại và index của module:

| Bảng | Nội dung |
|---|---|
| `SupportSlaPolicies` | Cấu hình theo ưu tiên và mốc nhận ticket mới |
| `SupportSlaCycles` | Các đợt xử lý, hạn đã chốt, phản hồi đầu tiên/kết thúc và lần quét tiếp theo |
| `SupportTicketFeedback` | Đánh giá theo chủ ticket và từng đợt |
| `SupportSlaReminders` | Hàng đợi nhắc, kết quả gửi, khóa xử lý và thời gian thử lại |

Không sửa cột hay dữ liệu của các bảng nghiệp vụ sẵn có. Migration đã được kiểm tra trên PostgreSQL riêng tại máy; chưa áp dụng database chung trong lượt triển khai này. Cơ chế khởi động sẽ áp dụng mọi migration đang chờ của nhánh, nên đối chiếu môi trường/migration trước khi khởi động mã mới nếu đang dùng database chung.

Kiểm tra danh sách và đối chiếu model:

```powershell
dotnet ef migrations list --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Api
dotnet ef migrations has-pending-model-changes --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Api -- --offline
```

## Test nhanh bằng giao diện

Dùng ít nhất một tài khoản khách hàng, một Staff và một Admin; có thể mở trình duyệt riêng/ẩn danh cho từng tài khoản. Nên dùng môi trường test để không tạo cảnh báo thử trên dữ liệu thật.

1. Admin mở **Hỗ trợ → Chất lượng hỗ trợ → Cấu hình thời hạn**. Ghi lại giá trị cũ của **Bình thường**, bật nhận ticket mới, đặt phản hồi `1`, giải quyết `3`, nhắc trước hạn `1` phút và lưu.
2. Khách hàng tạo **ticket mới** có ưu tiên Bình thường, nội dung nhận diện rõ như `TEST chất lượng hỗ trợ`. Nếu chưa phân công, Admin/Staff nhận ticket bằng thao tác hiện có.
3. Mở chi tiết: có đợt `1`, bắt đầu lúc tạo ticket, hạn phản hồi +1 phút, hạn giải quyết +3 phút. Với nhắc `1` phút, cảnh báo sắp hạn phản hồi xuất hiện ngay từ đầu; đợi worker tối đa khoảng 30 giây. Staff chỉ thấy ticket thuộc mình trong hàng đợi; Admin thấy toàn bộ.
4. Gửi tin bằng **khách hàng**: mốc phản hồi đầu tiên vẫn chưa có. Với ticket bàn giao AI, tin AI cũng không được ghi nhận thành phản hồi nhân viên.
5. Để test đúng hạn, Staff trả lời trước phút thứ nhất. Chi tiết phải hiện phản hồi **Đúng hạn**. Gửi thêm tin không đổi mốc đầu tiên. Chuyển ticket sang **Đã xử lý** trước phút thứ ba: giải quyết đúng hạn, ngừng cảnh báo của đợt.
6. Khách hàng tải lại chi tiết, chọn `4` sao và nhận xét rồi gửi. Có lời cảm ơn và đánh giá đã lưu; không còn nút gửi đánh giá đợt đó. Một tài khoản khác không xem/đánh giá được ticket này.
7. Tạo **ticket thứ hai**, để Staff không trả lời. Sau hơn 1 phút và một lượt worker, lọc **Quá hạn** thấy ticket; Admin và Staff nhận cảnh báo phản hồi quá hạn. Đợi hơn 3 phút có cảnh báo giải quyết quá hạn riêng. Để trang mở thêm vài lượt quét, số thông báo cùng ngưỡng không tiếp tục tăng.
8. Giải quyết ticket thứ hai mà không trả lời: phản hồi **Kết thúc chưa phản hồi**, giải quyết **Hoàn thành trễ**. Nếu luồng ticket cho phép, mở lại: có đợt `2`, hạn mới; đợt `1` còn nguyên. Sau khi kết thúc đợt `2`, khách hàng có thể đánh giá riêng đợt này.
9. Báo cáo hiệu suất: chọn ngày bắt đầu của các ticket thử và bấm **Áp dụng bộ lọc**. Đối chiếu tỷ lệ theo công thức trên; rê chuột/chạm/click hoặc Tab tới cột biểu đồ để xem số liệu. Chọn kỳ không có dữ liệu phải hiện `—` ở tỷ lệ/điểm.
10. Test quyền: Staff không thấy tab cấu hình, không sửa được cấu hình bằng API; thay tham số `staffId` không làm lộ công việc người khác. Admin mở hai phiên cùng cấu hình, lưu phiên thứ nhất rồi lưu phiên cũ: phiên cũ báo cấu hình đã thay đổi và cho tải lại.
11. Khôi phục cấu hình đã ghi ở bước 1. Các đợt test đã tồn tại vẫn giữ hạn `1/3` phút; cấu hình cũ áp dụng cho đợt/ticket tiếp theo.

Lưu ý: sửa cấu hình rồi dùng lại ticket đã tạo trước đó không phải cách test thời hạn mới. Luôn tạo ticket mới hoặc mở một đợt mới hợp lệ.

## API

Tất cả endpoint dùng xác thực hiện có và trả `ApiResponse`:

| Method/path dưới `/api/support-quality` | Quyền |
|---|---|
| `GET policies` | Admin |
| `PUT policies/{priority}` | Admin; body `enabled`, `responseMinutes`, `resolutionMinutes`, `warningMinutes`, `version` |
| `GET queue` | Admin/Staff; phân trang `page`, `pageSize` (tối đa 50); `keyword`, `priority`, `state`, `staffId`, `unassigned` |
| `GET report` | Admin/Staff; `fromDate`, `toDate` dạng `yyyy-MM-dd`, `priority`, `staffId` |
| `GET staff` | Admin/Staff; Staff chỉ nhận tài khoản mình |
| `GET tickets/{id}` | Admin/Staff hoặc chủ ticket |
| `POST tickets/{id}/feedback` | Chủ ticket đã kết thúc; body `rating`, `comment`; thành công `201` |

`state`: `Pending`, `DueSoon`, `Overdue`, `Resolved`. Sai đầu vào trả `400`, chưa đăng nhập `401`, sai vai trò `403`, không sở hữu ticket `404`, đánh giá lặp/trạng thái không hợp lệ/cấu hình cũ `409`.

## Kiểm thử tự động

Các test mới kiểm tra mốc thời hạn, chỉ ghi phản hồi con người, rollback chung transaction, chốt cấu hình, mở lại, tắt/bật cấu hình, ticket cũ, phân quyền API, đánh giá một lần, phân trang, mẫu số báo cáo, nhắc chống trùng/thử lại/hủy, migration và xử lý đồng thời trên PostgreSQL.

Chạy test thông thường dùng SQLite trong bộ nhớ (không kết nối database nhóm):

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter 'FullyQualifiedName~SupportQuality'
```

Để kiểm tra PostgreSQL, tạo database test **riêng** trên `127.0.0.1` có tên bắt đầu `movevn_support_test_`. Fixture từ chối host/database khác và mỗi test tạo schema UUID riêng rồi dọn schema đó:

```powershell
$env:SUPPORT_QUALITY_TEST_PG='Host=127.0.0.1;Port=5441;Database=movevn_support_test_quality;Username=postgres;Pooling=false'
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter 'FullyQualifiedName~SupportQuality'
Remove-Item Env:SUPPORT_QUALITY_TEST_PG
```

Frontend có `tests/e2e/support-quality.spec.ts`; chạy Vite ở `127.0.0.1:5299`, sau đó:

```powershell
$env:PLAYWRIGHT_BASE_URL='http://127.0.0.1:5299'
$env:PLAYWRIGHT_CHANNEL='chrome'
npx playwright test support-quality.spec.ts --workers=2
```

E2E giả lập API/notification, không ghi database chung. Lượt xác minh cuối: 101 bài backend qua, 2 bài PostgreSQL của module report-center bỏ qua vì chưa cấu hình biến môi trường riêng của chúng; cả 4 bài PostgreSQL mới của support-quality đã chạy và qua. Frontend 16 bài qua trên desktop/mobile, TypeScript/ESLint phạm vi thay đổi và production build qua.
