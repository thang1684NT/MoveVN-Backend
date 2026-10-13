# Báo cáo thống kê Admin / Staff

## Bổ sung CCCD / OTP (07/10/2026)

Ở mục **Người dùng**, admin và staff cùng dùng `GET /api/reports/statistics/verification`.
Endpoint chỉ đọc, yêu cầu role Admin/Staff, dùng bộ lọc ngày UTC+7 và giới hạn khoảng ngày giống báo cáo hiện có.
`ReportVerificationService` tổng hợp trực tiếp các trường cần thiết của OtpCodes và VerificationRequests trong một transaction RepeatableRead.
Không trả email, mã/hash OTP, IP, ảnh, số CCCD hay nội dung OCR. Không đổi schema, migration hoặc workflow OTP/CCCD/hợp đồng/PIN và không tạo nhật ký giả để bù số cũ.

| Chỉ số | Cách tính |
|---|---|
| OTP tạo trong kỳ | Số bản ghi OtpCode có CreatedAt trong kỳ, kể cả UserId null và mỗi lần gửi lại tạo mã mới |
| OTP đã dùng/chưa dùng | IsUsed hiện tại của các mã **tạo trong kỳ**; chưa dùng bao gồm mã hết hạn |
| OTP thất bại đã lưu | Tổng Attempts hiện tại trên các mã **tạo trong kỳ**; mỗi mã có thể có nhiều lần nhập sai/hết hạn trước khi dùng thành công |
| OTP xác nhận trong kỳ | IsUsed=true và UsedAt trong kỳ, **kể cả mã tạo trước kỳ**; không suy UsedAt từ CreatedAt |
| OTP theo mục đích | Register, VerifyEmail, ForgotPassword, BankAccountUpdate, SetupPin, ForgotPin, ContractView, ContractSign, cùng mục đích mới nếu dữ liệu phát sinh; các nhóm chưa phát sinh vẫn hiển thị 0 |
| Yêu cầu CCCD tạo trong kỳ | Type=NationalId và CreatedAt trong kỳ; gửi lại tính yêu cầu mới, không tính DriverLicense |
| Tài khoản gửi CCCD | Số UserId duy nhất trong các yêu cầu CCCD tạo trong kỳ |
| Trạng thái CCCD và tỷ lệ | Trạng thái hiện tại của yêu cầu **tạo trong kỳ**, mẫu số là tổng yêu cầu tạo trong kỳ; giữ cả trạng thái mới/không nhận diện |
| CCCD xác minh trong kỳ | Hồ sơ hiện Verified, ngày ReviewedAt (ưu tiên) hoặc ProcessedAt trong kỳ, kể cả hồ sơ tạo trước kỳ; bao gồm xác minh tự động và admin/staff duyệt |

**Giới hạn dữ liệu được thể hiện trên giao diện:** Attempts không có timestamp cho từng lần thử, nên không thể dùng để đếm toàn bộ lần xác nhận thất bại phát sinh trong kỳ. Các lần vượt giới hạn, dùng lại mã, không tìm thấy mã không tăng Attempts trong workflow hiện có. CCCD chỉ có kết quả/ngày xử lý gần nhất, chưa có đầy đủ lịch sử từng lần duyệt. Mã đã dùng hoặc CCCD đã xác minh thiếu timestamp vẫn tính trong trạng thái cohort; giao diện cảnh báo và không gán ngày giả cho chỉ số sự kiện trong kỳ.

Nhật ký tài khoản được ghi rõ là nguồn nhật ký (TTL 90 ngày). Bảng loại sự kiện được thu gọn và chú thích phạm vi; các sự kiện xác thực ít được ghi trước đây không được dùng thay cho số liệu OTP/CCCD mới. Hai nguồn độc lập và không cộng chung thành “tổng lượt test”. Tìm kiếm/phân trang tài khoản không làm thay đổi thống kê xác thực. Endpoint mới lỗi có thông báo và Thử lại riêng; nhật ký Mongo không truy cập được vẫn có báo cáo xác thực. CSV tổng quan giữ phạm vi cũ và không xuất số liệu xác thực mới.

Kiểm tra: 38 test báo cáo đạt, gồm ranh giới ngày UTC+7, mã/hồ sơ tạo trước kỳ, ưu tiên ReviewedAt, missing timestamps, nhiều mục đích, mã không có tài khoản, trạng thái mới, dữ liệu rỗng và API thực tế 401/403/200 cho anonymous/Customer/Owner/Admin/Staff. Truy vấn PostgreSQL chỉ đọc cho kỳ 07/09–06/10/2026 xác nhận 74 mã OTP được tạo, 50 xác nhận trong kỳ và 30 yêu cầu CCCD, 4 xác minh trong kỳ tại thời điểm kiểm tra 07/10/2026; số liệu có thể thay đổi theo dữ liệu phát sinh.

Frontend build và ESLint các file liên quan đạt. Playwright kiểm tra Admin/Staff với số liệu tổng hợp trên, mục đích hợp đồng/PIN, tìm kiếm/phân trang không đổi xác thực, Làm mới, lỗi/thử lại và xóa số cũ khi lỗi; layout 360/390/768/1440 px, sáng/tối, dữ liệu rỗng, Mongo unavailable và cảnh báo thiếu timestamp đều đạt. Không gọi API thay đổi nghiệp vụ trong kiểm thử UI. Dependencies mới trên development thiếu extension-image/dompurify trong lockfile và có xung đột peer Tiptap; môi trường kiểm tra dùng `npm install --legacy-peer-deps --package-lock=false --no-audit --no-fund`, không sửa package.json/lockfile trong bản fix báo cáo này.

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter "FullyQualifiedName~ReportVerificationTests|FullyQualifiedName~ReportExplorerTests|FullyQualifiedName~StatisticalReportTests"
```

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

## Mở rộng 5 tab cho Admin và Staff

Sidebar và hai đường dẫn `/admin/reports`, `/staff/reports` giữ nguyên. Bên trong có đúng thứ tự: Tổng quan kinh doanh, Booking, Xe & khai thác, Người dùng, Hỗ trợ & vận hành. Hai tab cũ giữ nguyên nội dung và cách tính. Ba tab mới tải dữ liệu khi được mở, dùng bộ lọc thời gian chung, hủy request cũ và có trạng thái tải/lỗi/thử lại/rỗng. Tab hỗ trợ điều hướng bằng phím trái/phải/Home/End; các bảng dài cuộn ngang riêng.

Controller mới `ReportExplorerController` và service `ReportExplorerService` chỉ đọc dữ liệu. Ba endpoint mới đều yêu cầu Admin hoặc Staff:

| Endpoint | Nội dung |
| --- | --- |
| `GET /api/reports/statistics/bookings` | Thống kê trạng thái và lịch sử booking phân trang |
| `GET /api/reports/statistics/vehicles` | Xe có booking theo ngày, số booking/ngày khai thác từng xe, xe chưa có booking |
| `GET /api/reports/statistics/users` | Tài khoản mới, vai trò hiện tại, nhật ký hoạt động tài khoản |

Các endpoint nhận `fromDate`, `toDate`, `granularity`, `page` (1..100000), `pageSize` (1..50), `keyword` (tối đa 100 ký tự). Booking nhận thêm `status`; xe nhận `onlyWithoutBookings`. Các tổng thống kê không thay đổi khi tìm kiếm/phân trang danh sách.

**Booking:** cohort theo `CreatedAt` trong kỳ; các trạng thái hiện tại gồm Pending, Approved, DepositPaid, Confirmed, InProgress, Completed, Cancelled, Rejected. “Đang chạy” chỉ InProgress; đơn Approved/DepositPaid/Confirmed hiển thị riêng là chuẩn bị trước nhận xe. Tỷ lệ từng trạng thái = số đơn trạng thái đó / tổng đơn tạo trong kỳ; tổng bằng 0 thì tỷ lệ bằng 0. Danh sách sắp ngày tạo giảm dần rồi ID giảm dần để phân trang ổn định.

Bấm dòng booking mở chi tiết ngay trong tab, có nút quay lại danh sách và giữ bộ lọc/trang danh sách. Chi tiết dùng các GET hiện có: booking theo ID, hợp đồng theo booking, nội dung/PDF hợp đồng và biên bản inspection. Hiển thị các phiên bản hợp đồng, ký chủ xe/khách, check-in/out, ảnh, tình trạng xe, xác nhận khách và lịch sử trạng thái. Không gọi tạo hợp đồng, ký, duyệt/hủy booking hoặc xác nhận bàn giao.

**Xe & khai thác:** phạm vi xe là xe có `CreatedAt` trước cuối kỳ, gồm mọi trạng thái. Booking hợp lệ có trạng thái Approved/DepositPaid/Confirmed/InProgress/Completed, tạo trước cuối kỳ, khoảng thuê hợp lệ giao với kỳ `[StartDate, EndDate)`. Đơn tạo trước kỳ nhưng thuê trong kỳ vẫn được tính; Pending/Cancelled/Rejected bị loại. Mỗi xe chỉ đếm một lần mỗi ngày Việt Nam dù có nhiều booking; số booking từng ngày vẫn đếm các đơn riêng. `BookedDays` đếm ngày có booking của xe trong kỳ, không cộng trùng ngày. Booking kết thúc đúng nửa đêm không tính vào ngày kế tiếp. Xe chưa có booking là xe không có đơn hợp lệ giao với kỳ, không có nghĩa là chưa từng được đặt. Đây là lịch đặt theo trạng thái hiện tại, không chứng minh số giờ sử dụng thực tế.

**Người dùng:** tài khoản mới tính theo ngày tạo, grouped theo ngày/tuần/tháng; danh sách tìm theo họ tên, hiển thị vai trò/trạng thái hiện tại. `ReportActivityReader` tổng hợp MongoDB `user_activity_logs` theo `Timestamp` và `UserId` có mã tài khoản. Lượt hoạt động là số sự kiện đã ghi (cả sự kiện thất bại nếu có mã tài khoản); tài khoản có hoạt động là số UserId duy nhất, không suy từ LastLoginAt/LastSeenAt và không cộng số tài khoản theo từng ngày để ra toàn kỳ. Không phải lượt xem trang, phiên online hoặc DAU của toàn ứng dụng. Không trả IP, user-agent, session hay properties trong nhật ký. Nếu Mongo chưa cấu hình, lỗi hoặc quá thời gian: `available=false`, các tổng là null; giao diện hiện dấu “—” và thông báo thiếu nguồn, tài khoản mới vẫn hoạt động. Mongo và PostgreSQL là hai nguồn riêng, không chung snapshot.

CSV tổng quan hiện có vẫn giữ nguyên nội dung hai nhóm kinh doanh/vận hành; không xuất toàn bộ ba danh sách mới qua nút này. Không thay đổi sidebar, booking/contract/auth service, schema, migration hoặc cách ghi activity log.

Kiểm tra mở rộng: `ReportExplorerTests` cùng `StatisticalReportTests` có 29 test đạt; truy vấn chỉ đọc trên PostgreSQL và MongoDB thực tế đã kiểm tra cho day/week/month, tổng/series khớp. Kiểm thử HTTP với xác thực giả lập kiểm tra quyền và validation cả ba endpoint; kiểm thử trình duyệt dùng dữ liệu giả lập để kiểm tra năm tab, tìm kiếm/phân trang, chi tiết booking, nội dung/PDF hợp đồng, check-in/out, quay lại, lỗi/thử lại, nhật ký không truy cập được và layout Staff trên màn hình nhỏ.

### Rà soát giao diện sau triển khai

Đã kiểm tra thêm ở viewport 360/390/768/1440 px, sáng/tối và thao tác bàn phím. Bảng mới giữ chiều rộng đọc được, cuộn ngang trong vùng riêng và có chỉ dẫn trên mobile; chữ tên người/xe không bị bẻ từng từ. Biểu đồ mới đo chiều rộng vùng chứa để giữ chữ 12 px khi đổi kích thước màn hình. Trang báo cáo dùng inline-size containment để bảng không ép rộng layout khi sidebar hiển thị ở tablet, không sửa MainLayout/Sidebar/Header dùng chung.

Ba bộ tìm kiếm có nút Xóa lọc. Khi tìm kiếm hoặc chuyển trang trong cùng kỳ, các tổng/biểu đồ được giữ trong lúc cập nhật; danh sách cũ tạm ẩn đến khi nhận dữ liệu mới. Nếu tải lỗi, số liệu cũ bị xóa và hiển thị lỗi/thử lại. Khi mở booking, đợi dữ liệu tải xong rồi cuộn/focus tới phần chi tiết; khi quay lại trả focus tới mã booking vừa chọn. Chi tiết hiển thị tên khách/chủ xe lấy từ dòng lịch sử thay vì chỉ ID. Nhãn Chờ duyệt/Đang chạy thống nhất trong tab Booking; trạng thái xe có nhãn riêng.

Ở ba tab mới, nút xuất được ghi rõ CSV tổng quan, kèm giải thích phạm vi kinh doanh/vận hành; nội dung CSV cũ giữ nguyên. Kiểm thử trình duyệt xác nhận các chỉnh sửa trên, bộ lọc/phân trang, nội dung/PDF hợp đồng, check-in/out, lỗi/thử lại và không phát sinh gọi API thay đổi nghiệp vụ. Build/ESLint frontend đạt, 29 test báo cáo vẫn đạt. Lỗi tràn nhẹ của Header dùng chung ở mobile vẫn là giới hạn có sẵn đã nêu ở trên.
