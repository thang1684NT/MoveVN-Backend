# Booking, hợp đồng, thanh toán và ví — đợt sửa 06/10/2026

## Luồng sau sửa

| Sự kiện | Biến động tiền và điều kiện |
| --- | --- |
| Nạp ví thành công | Ghi nhận số tiền thực nhận; một payment chỉ ghi có ví một lần. |
| Thanh toán cọc booking | Ghi có tiền nhận, trừ ví và tăng escrow trong cùng transaction. Chỉ phân bổ khi booking và hạn thanh toán còn hợp lệ, số tiền đúng yêu cầu. |
| Tiền về muộn hoặc sai số tiền | Tiền nằm trong ví khách; payment được ghi nhận đã hoàn vào ví, không được tính thêm vào escrow hoặc khoản hoàn khi hủy booking. Đây không phải hoàn về ngân hàng. |
| Gia hạn | Giữ phí giao xe, tính lại giảm giá thuê dài ngày và phí nền tảng; không cộng phí nền tảng vào tiền thuê của khách. Khoản cọc bổ sung gắn với phiên bản hợp đồng. Chưa trả đủ thì chưa ký được. |
| Hủy gia hạn | Chỉ hoàn khoản bổ sung của phiên bản đang hủy, khôi phục dữ liệu và trạng thái hợp đồng trước đó. Khoản cũ không xác định được phiên bản phải đối soát. |
| Hủy booking | Chính sách hoàn/phạt áp dụng lên escrow đang giữ thực tế. Tổng payment lịch sử không phải số tiền được phép hoàn. |
| Quyết toán chuyến hoàn tất | Chia escrow thực tế thành phí nền tảng và tiền chủ xe. Escrow bằng 0 không được thay bằng số cọc trên báo giá. Mỗi booking chỉ quyết toán một lần. |
| Chi tiền tự động cho chủ xe | Trong transaction quyết toán: ghi có ví, giữ tiền và tạo withdrawal Pending liên kết bút toán thật. Sau commit, worker mới gọi ngân hàng. Nếu thiếu tài khoản ngân hàng hoặc đang có withdrawal khác, thu nhập vẫn nằm trong ví để rút sau. |
| Duyệt rút tiền | Lưu NeedsManualReview trước khi gọi PayOS, dùng tham chiếu/idempotency key WD{id}. Từ thời điểm này không được hủy hoặc hoàn tiền chỉ vì timeout. |
| Đối soát rút tiền | Approved nghĩa là đã tạo lệnh, chưa khẳng định ngân hàng chuyển xong. Chỉ Completed khi PayOS trả SUCCEEDED và khớp tham chiếu, số tiền, ngân hàng, tài khoản. Không tạo payout mới trong thao tác đối soát. |
| Từ chối sau khi gửi ngân hàng | Chỉ giải phóng tiền khi tra được đúng lệnh với trạng thái FAILED. PROCESSING, không tìm thấy lệnh và lỗi mạng đều tiếp tục giữ tiền. |
| Admin điều chỉnh ví | Bắt buộc số nguyên VND, lý do và UUID chống trùng từ client. Retry cùng UUID và cùng nội dung chỉ trả kết quả hiện tại; tái sử dụng UUID cho nội dung khác bị từ chối. Không cho số dư âm. |

Wallet/withdrawal dùng Version; booking/payment/contract dùng Revision. Token tự tăng khi cập nhật; ghi từ dữ liệu cũ bị từ chối. Các unique key của bút toán vẫn bảo vệ chống ghi trùng. Transaction SQL là ranh giới nguyên tử của các thay đổi nội bộ; lời gọi ngân hàng chạy ngoài transaction quyết toán.

Worker quét mỗi 30 giây, tự duyệt withdrawal AutoPayout đã commit và đối soát mọi yêu cầu Approved/NeedsManualReview. Kết quả `SUCCEEDED` hoàn tất bút toán, `FAILED` hoàn lại ví đúng một lần; `PROCESSING`, không tìm thấy lệnh hoặc lỗi mạng tiếp tục giữ tiền. Yêu cầu quá 15 phút phát log `PAYOUT_RECONCILIATION_OVERDUE`. Mỗi yêu cầu dùng DbContext riêng và lỗi mạng sau khi gửi lệnh không kích hoạt chuyển tiền lần hai.

## Triển khai

1. Sao lưu và kiểm tra lịch sử migration của môi trường đích. Migration mới là `20261006094445_HardenMoneyFlowConcurrency`; workspace còn có các migration thay đổi bằng lái trước đó, phải xem đầy đủ chuỗi migration trước khi áp dụng.
2. Dừng ghi tiền và các worker của phiên bản cũ trong thời gian chuyển phiên bản. Không chạy đồng thời phiên bản cũ không tăng token với phiên bản mới.
3. Áp dụng migration bằng quy trình triển khai của hệ thống, trước khi chạy API/worker mới. Có thể xem trước [SQL migration](money-flow-migration.sql), được sinh offline cho bước từ AddLicenseExpiryStatus đến HardenMoneyFlowConcurrency; script này không có tính idempotent. Đợt sửa này chưa áp dụng migration vào database đang vận hành.
4. Chạy [money-flow-reconciliation.sql](money-flow-reconciliation.sql) trên bản sao hoặc trong phiên chỉ đọc, sau migration. Kết quả là danh sách cần điều tra, không phải lệnh sửa số dư. Migration chỉ gán phiên bản top-up khi tìm thấy tham chiếu trong idempotency key hoặc ghi chú; dữ liệu không xác định phải đối chiếu riêng.
5. Đối chiếu payout cũ với PayOS, đặc biệt AutoPayout từng ghi Completed ngay khi tạo lệnh, withdrawal thiếu bút toán và các lệnh không có mã payout. Không tạo lại lệnh hoặc hoàn tiền bằng suy đoán từ trạng thái nội bộ.
6. Cấu hình `platform_wallet_user_id` bằng User ID của Admin nhận phí nền tảng; nếu có nhiều Admin mà chưa cấu hình, quyết toán sẽ dừng để tránh ghi phí nhầm ví. Đồng thời cấu hình bộ khóa chi hộ riêng: PAYOS__PayoutClientId, PAYOS__PayoutApiKey, PAYOS__PayoutChecksumKey. Theo dõi số lượng/tuổi của NeedsManualReview và cảnh báo PAYOUT_REF_PERSIST_FAILED/PAYOUT_RECONCILIATION_OVERDUE.
7. Kiểm tra staging với PostgreSQL, Redis và kênh PayOS thử nghiệm: webhook lặp/đến muộn; hủy đồng thời với trả tiền; hai lần gia hạn rồi hủy lần cuối; hai worker cùng xử lý; ngân hàng thành công nhưng API timeout; restart sau khi lưu trạng thái giữ tiền. Chỉ mở lại dòng tiền sau khi đối chiếu sổ ví, escrow và ngân hàng khớp.

## Trạng thái chưa tự xử lý

- Crash ngay sau khi lưu NeedsManualReview nhưng trước khi gửi PayOS có thể khiến không tìm được lệnh. Hệ thống giữ tiền và chờ đối soát; chưa tự giải phóng hay tự gửi lại vì không có bằng chứng kết quả.
- Dữ liệu lịch sử thiếu liên kết, số dư đã sai hoặc hợp đồng thiếu snapshot không tự được sửa bởi cơ chế chống trùng mới.
- Phần tiền thuê còn lại thanh toán trực tiếp ngoài hệ thống cần chứng từ/đối soát vận hành riêng; escrow không chứng minh toàn bộ tiền thuê đã được trả.
- Ví nhận phí nền tảng đã được khóa bằng `platform_wallet_user_id` (hoặc Admin duy nhất trong giai đoạn chuyển đổi); mô hình ví hiện tại vẫn không thay thế sổ kế toán kép và đối soát ngân hàng.

## Kiểm chứng trong workspace

Đã chạy toàn bộ test backend: 692 đạt, 19 bỏ qua, 4 lỗi có từ trước (ba test quy tắc tên/hạng mục xe và một test múi giờ lịch thuê). Nhóm booking/hợp đồng/payment/ví/withdrawal có thêm kiểm thử worker, ví nền tảng, idempotency điều chỉnh ví và đối chiếu bút toán giữ tiền; các test liên quan vừa bổ sung đều đạt. Ba test PostgreSQL bị skip do chưa có connection test.

`npm run check` thành công. `dotnet ef migrations has-pending-model-changes --project src/MoveVN.Infrastructure --startup-project src/MoveVN.Infrastructure --no-build -- --offline` xác nhận model khớp migration. Bộ test PostgreSQL tách riêng tạo một schema ngẫu nhiên, kiểm tra khóa đồng thời của ví, rollback số dư cùng sổ giao dịch và unique index của withdrawal; đặt `MONEY_TEST_POSTGRES` để chạy. Máy phát triển hiện chưa có PostgreSQL/connection test nên các test này được skip, không được coi là đã xác nhận trên database thật. Không gọi ngân hàng thật hoặc thay đổi số dư môi trường vận hành trong đợt sửa này.
