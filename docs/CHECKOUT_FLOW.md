# Checkout và xe trả trễ ảnh hưởng chuyến tiếp theo

## Luồng đã triển khai

1. Khách báo trả xe: lưu `CustomerReportedReturnAt`, chuyển `Returning`. Chưa bắt đầu thời gian chờ chủ xe xác nhận.
2. Chủ xe nhập `actualReturnAt` (ISO UTC hoặc giờ Việt Nam không có offset), tải 1–12 ảnh. Giờ bàn giao phải nằm giữa lúc bắt đầu thuê và hiện tại. Thời điểm lập biên bản vẫn được lưu riêng.
3. Upload ảnh xong, lưu biên bản, liên kết ảnh, trạng thái booking và phụ phí `PendingConfirmation` trong cùng transaction. Chưa thu tiền. Retry sau commit trả lại biên bản đã lưu. File đã upload nhưng transaction thất bại có thể còn trên Cloudinary và cần dọn theo chính sách lưu trữ; không có khoản tiền nào được commit từ checkout đó.
4. Khách xem giờ bàn giao và số tiền trên cả hai màn hình booking. Có thể mở tranh chấp khi `Returning` và đã có biên bản, kể cả đã quá 48 giờ từ lúc lập biên bản nhưng chưa xác nhận. Khi tranh chấp còn mở, không chấp nhận/thu phụ phí checkout.
5. Khách chấp thuận biên bản/phụ phí: chuyển `Returned`, gán `ReturnedAt` bằng giờ xác nhận; chuyển phí chờ xác nhận sang `Unpaid` và thử thu đủ từ ví. Đủ thì `Charged`, thiếu thì giữ `Unpaid`. Thay đổi trạng thái và tiền cùng transaction. Chỉ thu phí `LateReturn`; không tự thu khoản bồi thường theo hướng thanh toán khác.
6. Chủ xe xác nhận hoặc hệ thống tự xác nhận sau thời hạn cấu hình (mặc định 72 giờ tính từ bước 5), không có tranh chấp mở. Giải ngân vẫn chờ 48 giờ sau `Completed` theo chính sách hiện tại.
7. `Returning` quá 24 giờ có cảnh báo cho khách, chủ và nhân viên; không tự ký/chấp nhận phụ phí thay khách.

## Xe chưa trả và khách kế tiếp

- Chặn tạo biên bản nhận xe và xác nhận nhận xe (kể cả nhân viên override hợp đồng) khi còn một chuyến `InProgress`/`Returning` cùng xe chưa có biên bản trả xe. Biên bản trả xe do chủ xe lập xác nhận xe đã được bàn giao lại; tranh chấp nội dung/phụ phí không đồng nghĩa xe vẫn ở khách trước.
- Worker reminder quét tối đa mỗi 5 phút khi được bật. Xe quá hạn chưa có biên bản trả được cảnh báo. Các booking `Approved`/`DepositPaid` cùng xe sắp nhận trong 2 giờ hoặc đã đến giờ được cảnh báo cho khách kế tiếp, chủ xe và nhân viên. Dùng khóa chống trùng riêng từng người nhận.
- Đến giờ nhận xe mà chưa được giao, khách đã cọc và chưa có biên bản nhận xe có nút xác nhận hủy/hoàn toàn bộ cọc vào ví qua API báo không giao xe hiện có. Khách có thể tiếp tục chờ theo thỏa thuận thay vì bấm hủy.
- Tác vụ hủy quá hạn nhận xe và hủy hợp đồng quá hạn kiểm tra ảnh hưởng chuyến trước. Nếu xe chưa trả, hoặc giờ trả thực tế của chuyến trước muộn hơn giờ bắt đầu booking này, hoàn đủ escrow thực giữ; không áp dụng mất cọc của khách sau. Kiểm tra cả chuyến trước đã `Returned`/`Completed` để không mất bằng chứng khi xe đã về.
- Không tự chuyển cọc giữa hai khách, không tự tạo khoản bồi thường thiệt hại. Phí trả trễ theo hợp đồng thuộc luồng khách trước–chủ xe; thiệt hại bổ sung cần chứng cứ, thỏa thuận/xử lý tranh chấp. Đổi xe hoặc đổi lịch cần được hai bên thống nhất qua quy trình phù hợp, chưa tự động thực hiện.
- Khoảng đệm 60 phút đã triển khai: lịch mới phải cách cả booking trước và sau tối thiểu một giờ. Khi chuyến đã trả, giữ một giờ chuẩn bị từ giờ bàn giao thực tế (dữ liệu cũ thiếu giờ dùng EndDate). Tạo/xác nhận check-in cũng kiểm tra xe còn đang chuẩn bị. Chi tiết: [BOOKING_TURNAROUND.md](BOOKING_TURNAROUND.md).

## Triển khai và dữ liệu cũ

- Migration: `20261007003925_HardenCheckoutReturnTime`, sau `HardenMoneyFlowConcurrency`. Thêm nullable `InspectionReports.actual_return_at`. Không suy đoán giờ bàn giao thực tế của biên bản cũ.
- SQL để review: [checkout-migration.sql](checkout-migration.sql), sinh offline, không idempotent.
- Migration sửa mốc `ReturnedAt` của booking đang chờ chủ nhận dựa trên lịch sử chuyển `Returned`; nếu thiếu lịch sử dùng `UpdatedAt`. Không thay số dư, không tự hoàn các phí lịch sử. Down migration bỏ cột mới nhưng không khôi phục mốc thời gian đã sửa.
- Triển khai đồng bộ API/frontend và dừng worker phiên bản cũ trong lúc chuyển phiên bản. Client tạo checkout phải gửi `actualReturnAt`. Chạy migration trước khi bật API mới.
- Kiểm tra biên bản cũ thiếu ảnh/phụ phí và tiền đã thu sai bằng đối soát riêng. Retry mới không tự tái tạo các phần thiếu của biên bản lịch sử. Khoản phí cũ đã được thu không tự thu lại ở bước xác nhận mới.
- Những test dùng EF InMemory xác nhận nghiệp vụ và sổ ví; không chứng minh rollback/khóa trên PostgreSQL. Trước triển khai cần thử lỗi giữa các lần SaveChanges, checkout đồng thời với mở tranh chấp, hai lần tạo biên bản và xác nhận trùng trên PostgreSQL staging. Chưa chạy migration trên DB thật hoặc gọi PayOS trong đợt sửa này.

## Kết quả kiểm tra trong workspace

Luồng sửa biên bản, quyết định phụ phí, lịch sử và khoản còn nợ đã được bổ sung; xem [CHECKOUT_REVISIONS.md](CHECKOUT_REVISIONS.md). Các số test dưới đây là kết quả đợt checkout ban đầu, không phải lần kiểm tra mới nhất.

- 68 test liên quan checkout, phụ phí, dispute, lifecycle, ví và cảnh báo chạy đạt; bổ sung 13 test cho các trường hợp vừa sửa.
- Toàn bộ backend: 705 đạt, 19 bỏ qua, 4 lỗi nền trước đó (3 test danh mục xe và 1 test múi giờ lịch thuê). Các test mới đều đạt.
- `npm run check` đạt. Build backend đạt với các cảnh báo có sẵn. Dùng output riêng `.checkout-build` vì API đang chạy khóa DLL tại thư mục output mặc định.
- EF xác nhận model khớp migration. Migration và SQL chỉ được sinh để review, chưa áp dụng lên DB đang chạy.
