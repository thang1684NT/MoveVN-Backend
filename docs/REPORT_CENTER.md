# Trung tâm xuất và lưu báo cáo

Module dành cho **Admin và Staff**, nằm trong sidebar **Báo cáo thống kê → Xuất & lưu báo cáo**:

- Admin: `/admin/reports/exports`
- Staff: `/staff/reports/exports`

## Chức năng

1. Tạo file Excel `.xlsx` cho Tổng quan kinh doanh, Booking, Xe & khai thác, Người dùng hoặc Hỗ trợ & vận hành.
2. Chọn khoảng ngày, nhóm dữ liệu, bộ lọc phù hợp từng loại và các cột chi tiết cần xuất.
3. Lưu, sửa, dùng lại hoặc xóa mẫu bộ lọc.
4. Tạo lịch hàng tuần/hàng tháng theo giờ Việt Nam từ mẫu có kỳ tương đối; bật, tạm dừng, sửa và xóa lịch.
5. Theo dõi lịch sử xuất, tải file, hủy yêu cầu đang chờ/xử lý, thử lại yêu cầu thất bại hoặc dùng lại bộ lọc.

Mẫu, lịch và file thuộc **tài khoản tạo**. Admin cũng không được tải file riêng của một Staff khác. Phân quyền này chỉ áp dụng dữ liệu lưu của module; dữ liệu thống kê bên trong vẫn phản ánh phạm vi nền tảng như các báo cáo hiện có.

## Chạy trên máy

Backend và frontend cần chạy mã trên nhánh `feature/de180783-report-center` của cả hai repository.

Backend hiện có `ApplyDatabaseMigrationsAsync()` khi khởi động. **Khởi động lại backend bằng mã mới** sẽ áp dụng migration `20261008143228_AddReportCenter` theo cơ chế sẵn có, sau đó worker xuất báo cáo mới chạy. Frontend cần tải lại trang.

Migration mới chỉ tạo:

- `ReportTemplates`: tên mẫu, cấu hình bộ lọc, tài khoản tạo.
- `ReportSchedules`: mẫu sử dụng, tần suất, ngày/thứ, giờ, lần chạy kế tiếp/gần nhất.
- `ReportExportJobs`: yêu cầu xuất, kỳ ngày đã chốt, trạng thái, lease xử lý, metadata và nội dung file.

Có khóa ngoại đến bảng `Users`, index cho lịch đến hạn/hàng đợi/lịch sử và khóa duy nhất cho mỗi lần chạy lịch. Xóa lịch giữ các job đã tạo. Mẫu đang được lịch sử dụng phải xóa lịch trước khi xóa mẫu. Không thay đổi bảng hay luồng booking, tài chính, chat, CCCD/OTP.

Nếu dùng database chung với nhóm, đối chiếu các migration đang chờ trước khi khởi động mã mới, vì cơ chế khởi động hiện tại áp dụng **tất cả** migration chưa chạy. Có thể kiểm tra bằng:

```powershell
dotnet ef migrations list --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Api
```

Scaffold/kiểm tra model mà không cần kết nối database:

```powershell
dotnet ef migrations has-pending-model-changes --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Api -- --offline
```

## Cách kiểm tra bằng giao diện

1. Đăng nhập Admin, mở Báo cáo thống kê → Booking. Chọn kỳ, tìm kiếm và trạng thái, rồi bấm **Xuất Excel** tại Lịch sử booking. Form xuất phải giữ các bộ lọc đã áp dụng.
2. Đổi tên file, bỏ một cột, bấm **Tạo file Excel**. Trang chuyển sang Lịch sử xuất: Đang chờ → Đang tạo file → Hoàn thành. Worker quét mỗi 15 giây; lịch sử cập nhật mỗi 5 giây khi đang xem.
3. Tải và mở file. Kiểm tra sheet Thông tin, cột đã chọn, số dòng và bộ lọc. Số dòng chi tiết bao gồm các trang danh sách chưa mở.
4. Bấm **Dùng lại bộ lọc**. Khoảng ngày phải là ngày cố định của lần xuất trước, kể cả mẫu ban đầu có kỳ tương đối.
5. Tạo mẫu với kỳ **Tuần trước**. Lưu thành mẫu → Mẫu đã lưu → Tạo lịch. Chọn thứ/giờ hoặc ngày tháng/giờ. Thời gian kế tiếp hiển thị theo Việt Nam. Tạm dừng rồi bật lại để kiểm tra trạng thái.
6. Với một yêu cầu mới, bấm **Hủy** và xác nhận. Job chuyển Đã hủy và không có nút tải. Chỉ job Thất bại được Thử lại.
7. Đăng nhập Staff: thực hiện cùng các bước; mẫu/lịch sử riêng của Admin không được xuất hiện. API tải/sửa/xóa ID của tài khoản khác trả 404.
8. Kiểm tra giao diện sáng/tối và điện thoại: bảng có thể vuốt ngang, phân trang theo số, hộp lịch giữ focus bàn phím và đóng bằng Escape.

## Ý nghĩa dữ liệu

- **Booking**: các booking có ngày tạo trong kỳ, lọc từ khóa/trạng thái; trạng thái là trạng thái khi xử lý file. Sheet Tổng hợp/Trạng thái tính trên chính các dòng đã lọc.
- **Xe & khai thác**: xe được tạo trước cuối kỳ; số booking/ngày khai thác theo ngày thuê giao với kỳ, giữ quy tắc booking hợp lệ của báo cáo xe hiện có. Lọc tên/biển số và chỉ xe chưa có booking áp dụng cho cả danh sách lẫn tổng hợp trong file.
- **Người dùng**: tài khoản tạo trong kỳ, có thể lọc họ tên. Các sheet nhật ký hoạt động được ghi rõ là số liệu toàn nền tảng trong kỳ, không giới hạn theo danh sách tài khoản mới. Nguồn nhật ký không khả dụng để ô trống, không ghi thành 0. Đây là nhật ký đã ghi nhận, không thay thế báo cáo xác thực CCCD/OTP riêng.
- **Tổng quan**: số liệu theo định nghĩa của báo cáo kinh doanh hiện có, trend theo ngày/tuần/tháng, trạng thái booking và danh sách top xe từ nguồn tổng quan.
- **Hỗ trợ & vận hành**: số liệu hỗ trợ/tranh chấp, phân nhóm ticket và kết quả nhân viên từ nguồn thống kê hiện có; không xuất nội dung riêng tư của ticket.

Ngày lọc dùng UTC+7. Kỳ tương đối được chốt khi đưa yêu cầu vào hàng đợi, không đổi nếu phải chờ qua ngày mới. Dữ liệu được đọc khi worker xử lý; file đã lưu không thay đổi theo dữ liệu phát sinh sau đó.

Tuần trước là thứ Hai–Chủ nhật của tuần lịch trước; tháng trước là toàn bộ tháng lịch trước. Lịch tháng giới hạn ngày 1–28 để luôn có ngày chạy. Lần chạy kế tiếp luôn ở tương lai. Nếu backend ngừng lâu, khi trở lại chỉ tạo một báo cáo cho lần đến hạn gần nhất, tránh tạo hàng loạt báo cáo cũ.

## Giới hạn và xử lý lỗi

- Khoảng tùy chọn tối đa 366 ngày, không chọn ngày kết thúc tương lai.
- Mỗi file tối đa 20.000 dòng chi tiết và 10 MB; vượt giới hạn báo lỗi và yêu cầu thu hẹp bộ lọc, không trả file thiếu dòng.
- Lưu tối đa 50 mẫu, 20 lịch và hạn chế 10 yêu cầu thủ công đang chờ/xử lý mỗi tài khoản.
- File lưu 14 ngày kể từ khi hoàn thành; worker dọn nội dung hết hạn, lịch sử và bộ lọc vẫn được giữ. Không tự xóa dữ liệu nghiệp vụ.
- Job có lease 15 phút và timeout xử lý 5 phút. Worker khác chỉ khôi phục sau khi lease hết hạn. Ba lần xử lý bị gián đoạn sẽ chuyển Thất bại để người dùng thử lại.
- Hủy job hoặc thay lease ngăn worker cũ ghi đè kết quả. Tài khoản bị khóa/mất quyền Admin/Staff không được worker tiếp tục xuất; lịch của tài khoản đó bị tạm dừng.
- Tên, ID và dữ liệu nguồn được ghi bằng kiểu ô Excel phù hợp; chuỗi bắt đầu `=` không thành công thức, ID lớn giữ dạng text.

## API mới

Tất cả thuộc `/api/reports/center`, yêu cầu JWT Admin/Staff:

| Đường dẫn | Method | Mục đích |
| --- | --- | --- |
| `/catalog` | GET | Loại, cột, giới hạn |
| `/templates` | GET, POST | Danh sách riêng, lưu mẫu |
| `/templates/{id}` | PUT, DELETE | Sửa/xóa mẫu riêng |
| `/schedules` | GET, POST | Danh sách riêng, tạo lịch |
| `/schedules/{id}` | PUT, DELETE | Sửa/xóa lịch riêng |
| `/jobs` | GET, POST | Lịch sử phân trang/lọc trạng thái, tạo yêu cầu (202) |
| `/jobs/{id}/download` | GET | File XLSX, `Cache-Control: no-store` |
| `/jobs/{id}/cancel` | POST | Hủy yêu cầu |
| `/jobs/{id}/retry` | POST | Thử lại yêu cầu thất bại |

API danh sách job chỉ đọc metadata, không tải toàn bộ nội dung file từ database.

## Kiểm thử tự động

Backend, bao gồm các báo cáo cũ:

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter "FullyQualifiedName~ReportCenter|FullyQualifiedName~ReportWorkbook|FullyQualifiedName~StatisticalReport|FullyQualifiedName~ReportExplorer|FullyQualifiedName~ReportVerification"
```

Test quan hệ dùng SQLite riêng trong RAM; có thể chạy cùng test bằng PostgreSQL riêng để kiểm tra câu SQL/lease/giao dịch và migration thực tế:

```powershell
$env:REPORT_CENTER_TEST_PG = 'Host=127.0.0.1;Port=5439;Database=movevn_report_test_center;Username=report_test;Pooling=false'
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter "FullyQualifiedName~ReportCenter|FullyQualifiedName~ReportWorkbook"
Remove-Item Env:REPORT_CENTER_TEST_PG
```

Test PostgreSQL chỉ cho phép host `127.0.0.1`, database có tên bắt đầu `movevn_report_test_`; mỗi fixture có schema ngẫu nhiên. Không sử dụng connection string của database ứng dụng.

Frontend, chạy dev server trước:

```powershell
$env:PLAYWRIGHT_CHANNEL = 'chrome'
npx playwright test report-center.spec.ts
```

E2E dùng API fixture để kiểm tra thao tác/lỗi/quyền điều hướng ở desktop và mobile. Backend kiểm tra API phân quyền, persistence/worker và đọc lại XLSX bằng ClosedXML/OpenXML. Chưa kiểm thử bằng dữ liệu thật của database chung.
