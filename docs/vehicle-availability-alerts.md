# Thông báo khi xe trống

## Phạm vi và nghiệp vụ

- Customer/Owner theo dõi xe của người khác bằng một khoảng ngày giờ cụ thể. Chỉ nhận đăng ký khi xe được duyệt và khoảng đó đang bận. Xe đã trống thì trả hướng dẫn đặt xe ngay.
- Dùng `VehicleAvailabilityQuery` giống tìm xe/đặt xe: tính tất cả đơn chặn lịch, lịch chủ xe khóa, bàn giao sớm và 60 phút chuẩn bị giữa hai chuyến. Hủy một đơn chưa chắc khiến toàn bộ khoảng thuê trống.
- Ngày giờ nhập không có múi giờ được hiểu là giờ Việt Nam; dữ liệu lưu UTC. Giao diện và thông báo hiển thị giờ Việt Nam.
- Tác vụ nền kiểm tra mỗi phút. Chỉ gửi **thông báo trong app**, một lần cho mỗi đăng ký, khi toàn bộ khoảng thuê trống và tài khoản người theo dõi/chủ xe còn hoạt động. Không giữ chỗ, không bảo đảm xe vẫn trống khi mở thông báo.
- Xe ẩn hoặc tài khoản tạm ngừng: chưa gửi; tiếp tục kiểm tra đến giờ nhận. Đến giờ nhận thì hết hạn. Người theo dõi có đơn Pending/Approved/DepositPaid/Confirmed/InProgress/Returning chồng khoảng đó trên chính xe này thì dừng theo dõi, trạng thái `Booked`.
- Đăng ký trùng đang hoạt động trả lại bản ghi cũ. Có thể đăng ký lại sau khi hủy, nếu khoảng thuê vẫn bận. Giới hạn 50 đăng ký chưa đến giờ nhận đang hoạt động mỗi tài khoản; khóa theo tài khoản khi đăng ký để yêu cầu đồng thời không vượt giới hạn.
- Trạng thái: `Active`, `Notified`, `Cancelled`, `Expired`, `Booked`. Người dùng chỉ xem/hủy đăng ký của mình; hủy lại là thao tác an toàn.
- Worker khóa hàng PostgreSQL `FOR UPDATE SKIP LOCKED`. Thông báo và trạng thái được lưu trong cùng giao dịch. Khóa chống trùng thông báo theo ID đăng ký; lỗi realtime không làm mất thông báo đã lưu trong hộp thư.

## API

### Cấu trúc backend

- `MoveVN.Application/Modules/AvailabilityAlerts/DTOs`: request và response của tính năng.
- `MoveVN.Application/Modules/AvailabilityAlerts/Interfaces`: `IVehicleAvailabilityAlertService` và `IVehicleAvailabilityAlertRepository`.
- `MoveVN.Application/Modules/AvailabilityAlerts/Services/VehicleAvailabilityAlertService`: kiểm tra nghiệp vụ và điều phối giao dịch qua `IUnitOfWork`; không truy cập `AppDbContext`, EF hoặc SQL.
- `MoveVN.Infrastructure/Persistence/Repositories/VehicleAvailabilityAlertRepository`: toàn bộ truy vấn EF/SQL, khóa hàng, ghi đăng ký và cập nhật hủy. Dùng chung `VehicleAvailabilityQuery` để tính lịch bận.
- Controller và worker chỉ phụ thuộc interface service. Service được đăng ký tại `AddApplication`, repository tại `AddInfrastructure`.
- Việc tạo thông báo và đổi trạng thái vẫn lưu trong một giao dịch. Realtime chỉ chạy sau khi commit; cấu trúc mới không thay đổi schema hoặc API web/mobile.

| Phương thức | Đường dẫn | Chức năng |
| --- | --- | --- |
| GET | `/api/vehicle-availability-alerts?page=1&pageSize=20&vehicleId=10` | Danh sách riêng, tùy chọn lọc xe; ưu tiên đăng ký đang theo dõi |
| POST | `/api/vehicle-availability-alerts` | Body `{ "vehicleId": 10, "startDate": "2026-11-01T08:00:00+07:00", "endDate": "2026-11-02T08:00:00+07:00" }` |
| DELETE | `/api/vehicle-availability-alerts/{id}` | Hủy đăng ký đang hoạt động của chính tài khoản |

Metadata thông báo gồm `vehicleId`, `startDate`, `endDate`, `availabilityAlertId`, `targetPath`. Web mở chi tiết xe với lịch đã chọn; mobile mở màn chi tiết xe trong trung tâm theo dõi, có thể đặt xe với tài khoản có vai trò Customer.

## Cập nhật database trước khi dùng

Migration mới: `20261025160143_AddVehicleAvailabilityAlerts`. Migration chỉ tạo bảng đăng ký, ràng buộc và chỉ mục; không cập nhật dữ liệu booking hay bảng thông báo cũ. File Designer và snapshot do EF Core sinh.

Database phát triển đã được cập nhật. Với môi trường chưa có migration, khi triển khai chạy từ thư mục `MoveVN-Backend/src/MoveVN.Infrastructure` với kết nối database đúng môi trường:

```powershell
dotnet ef database update 20261025160143_AddVehicleAvailabilityAlerts --startup-project ../MoveVN.Api
```

Sau đó khởi động lại backend để chạy worker mới. Không chạy `database update` với `--offline`; tùy chọn này chỉ dùng tạo/kiểm tra migration và không có kết nối database thật.

## Kiểm thử

Các file backend nằm trong `tests/MoveVN.Tests`:

| File | Phạm vi |
| --- | --- |
| `VehicleAvailabilityAlertTests.cs` | Kiểm tra đầu vào, vòng đời, gửi thông báo và quyền xem dữ liệu |
| `VehicleAvailabilityAlertServiceTests.cs` | Nghiệp vụ qua interface giả lập, không dùng EF: khóa trước khi kiểm tra giới hạn và chỉ gửi realtime sau commit |
| `VehicleAvailabilityAlertWorkflowTests.cs` | Ma trận trạng thái booking, nhận xe sớm, trả thực tế, chuẩn bị xe, mốc nửa đêm Việt Nam và phân trang |
| `VehicleAvailabilityAlertApiTests.cs` | HTTP thật trong TestServer: xác thực, vai trò, chống giả mạo userId, model binding và cấu trúc phản hồi |
| `VehicleAvailabilityAlertRelationalTests.cs` | SQLite trong bộ nhớ: cập nhật hủy, unique index, check constraints, khóa ngoại và xóa liên đới |
| `VehicleAvailabilityAlertPostgresTests.cs` | PostgreSQL riêng: đăng ký đồng thời, giới hạn tài khoản, nhiều worker, rollback và lỗi realtime |

```powershell
dotnet test tests/MoveVN.Tests --output "$env:TEMP/MoveVN-availability-verification" --filter FullyQualifiedName~VehicleAvailabilityAlert
```

Kiểm thử đồng thời/giao dịch PostgreSQL chỉ chạy khi đặt biến `AVAILABILITY_ALERT_TEST_PG`. Bắt buộc host `127.0.0.1` và tên database bắt đầu bằng `movevn_availability_test_`. Mỗi test tạo/xóa schema riêng, không dùng chuỗi kết nối ứng dụng.

Client mobile: chạy từ `MoveVN-Mobile`:

```powershell
npx.cmd vitest run tests/availabilityAlerts.test.ts tests/availabilityAlertService.test.ts tests/availabilityAlertNavigation.test.ts
```

Web: chạy từ `MoveVN-FrontEnd`:

```powershell
npx.cmd playwright test --config playwright.availability-contracts.config.ts
```

Config web này chỉ chạy kiểm tra hàm/metadata, không mở trình duyệt hay khởi động web/API. Các trường hợp test được tham số hóa theo hành vi; số lượng trường hợp không đồng nghĩa số hàm test hoặc số dòng code.

Client kiểm tra ID an toàn, ngày giờ thực sự tồn tại, dữ liệu phân trang và xác nhận đăng ký/hủy đúng ID/xe/khoảng thuê. Trung tâm theo dõi mobile yêu cầu cả token và vai trò hợp lệ, lưu thế hệ phiên để không mở nhầm dữ liệu khi đổi tài khoản.

## Kiểm tra thủ công web/mobile

1. Dùng Customer A, mở chi tiết xe đang có booking của Customer B ở khoảng ngày còn trong tương lai.
2. Mở **Nhận thông báo khi xe trống**, chọn khoảng giờ chồng lịch bận, đăng ký. Gửi lại cùng khoảng không tạo thêm bản ghi đang hoạt động.
3. Web: menu **Thông báo xe trống** (`/availability-alerts`). Mobile: **Tài khoản → Thông báo xe trống**. Kiểm tra danh sách và hủy thử một đăng ký.
4. Với đăng ký còn hoạt động, hủy booking của B hoặc bỏ lịch chặn đúng nghiệp vụ. Chờ lượt quét tiếp theo, khoảng một phút sau khi giao dịch thay đổi lịch đã lưu.
5. Kiểm tra chuông thông báo; mở thông báo phải vào đúng xe, đúng ngày giờ Việt Nam. Lượt quét tiếp theo không gửi lại.
6. Giữ một booking/lịch khóa khác chồng một phần khoảng thuê: chưa được gửi. Kiểm tra thêm ngày nhận đã qua, xe ẩn, đăng ký đã hủy và người dùng khác không được xem/hủy đăng ký của A.

Không cần cài thêm thư viện cho chức năng này. Bộ thư viện mobile hiện tại vẫn cần đồng bộ với package-lock của nhánh development để các gói GPS/push hiện có hoạt động.

## Kết quả xác minh khi triển khai

- API biên dịch đạt với thư mục đầu ra riêng, không dừng backend đang chạy. Web `tsc --noEmit` đạt.
- Sau khi tách service/repository, 122 kiểm thử backend của module đạt khi chạy từ project kiểm thử chính; 5 kiểm thử PostgreSQL được bỏ qua vì chưa cấu hình database kiểm thử riêng. Không dùng SQLite hoặc fake repository để khẳng định cơ chế khóa PostgreSQL đã được xác minh.
- 77 kiểm thử mobile về ngày giờ, API client và điều hướng theo phiên đạt. 21 kiểm thử web về hợp đồng ngày giờ/metadata đạt.
- Đã cập nhật hai fake cũ trong `ContractServiceTests` và `SponsorSettlementAndFeeTests` để project kiểm thử biên dịch được với các interface hiện tại; 61 kiểm thử của hai nhóm đó cũng đạt. Chưa chạy toàn bộ suite của cả dự án.
- API dùng ID tài khoản dương từ phiên đăng nhập; thiếu ID hợp lệ trả 401 thay vì lỗi 500. Mã xe không dương bị model validation từ chối. Kiểm thử POST chạy qua model binding thật để kiểm tra attribute trên constructor parameter của record.
- Kiểm tra TypeScript mobile tổng còn thiếu module `expo-location`, `expo-device`, `expo-crypto`, `expo-notifications` trong node_modules hiện tại và fixture `tests/userProfile.test.ts` thiếu trường thống kê đánh giá. Không phát hiện lỗi TypeScript ở module mới.
- Migration đã được áp dụng trên database phát triển dùng để kiểm tra tính năng. Các môi trường khác vẫn cần cập nhật database khi triển khai. Chưa xác minh toàn bộ quy trình end-to-end; cần hoàn thành các bước kiểm tra thủ công ở trên.
