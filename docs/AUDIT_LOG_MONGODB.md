# Audit Log dùng MongoDB

MongoDB là nơi lưu và đọc nhật ký tập trung. Các thay đổi tiền, payment, withdrawal và booking vẫn thuộc giao dịch SQL của nghiệp vụ. Bảng SQL `AuditOutboxEvents` là hàng đợi chuyển sự kiện sang MongoDB, không thay thế MongoDB làm kho nhật ký.

## Lưu sự kiện đáng tin cậy

- Khi lưu thay đổi ví, bút toán, payment, withdrawal, booking, hợp đồng, biên bản hoặc phụ phí, `AppDbContext` tạo sự kiện trước–sau trong cùng giao dịch SQL. Payment và bút toán lưu mã tham chiếu, nguồn thanh toán, số tiền và trạng thái thực tế.
- Sự kiện chứa ID MongoDB cố định, tên người thao tác được chụp tại lúc lưu, vai trò, đối tượng, thời gian, mã truy vết yêu cầu và IP/trình duyệt nếu có HTTP request. Tác vụ nền được phân biệt bằng vai trò Hệ thống.
- API đăng ký `AuditExecutionContext` cho DbContext. Context tạo thủ công không có context này không tự phát sinh audit; các công cụ ghi dữ liệu ngoài ứng dụng cần cấu hình tương ứng hoặc cơ chế import riêng.
- Worker quét mỗi 5 giây, chuyển tối đa 100 sự kiện một lượt. MongoDB gián đoạn thì sự kiện vẫn nằm trong hàng đợi và được thử lại với khoảng chờ tăng dần, tối đa 5 phút.
- MongoDB chấp nhận một lần ghi cho cùng `_id`. Lần thử lại xác minh bản ghi đã tồn tại, không ghi đè hoặc tạo thêm log. Sau khi MongoDB lưu thành công và SQL xác nhận giao nhận, payload hàng đợi được xóa, chỉ còn thông tin giao nhận/chống import lại.
- Không thay đổi tiền khi thử gửi lại log. Lỗi ghi hàng đợi trong giao dịch tiền phải rollback cùng thay đổi nghiệp vụ.
- Audit mô tả nghiệp vụ và audit bút toán là các sự kiện khác nhau: ví dụ điều chỉnh ví có một dòng đổi số dư, một dòng bút toán và một dòng lý do điều chỉnh. Chúng dùng chung mã truy vết yêu cầu.

## Lịch sử cũ và trang tập trung

- Worker nhập các dòng audit SQL hiện có sang MongoDB, gồm tranh chấp, phạt nguội, hủy tự động và các ngoại lệ đã lưu SQL. Liên kết `LegacyAuditId` và ID MongoDB ổn định chống nhập trùng. Các dòng SQL cũ không bị xóa.
- Trang Admin kết hợp `audit_logs`, `user_management_audit_logs`, `contract_audit_logs` và `withdrawal_audit_logs`. Các lịch sử riêng hợp đồng/rút tiền/người dùng cũng đọc log mới trong collection tập trung.
- Writer hợp đồng cũ ghi hai lần: lịch sử hợp đồng có ghi chú và nhật ký chung chỉ có trạng thái. Trang tập trung giữ dòng lịch sử chi tiết khi tìm được cặp một–một: cùng hợp đồng, hành động, người/vai trò và trạng thái trước/sau; dòng chung được ghi sau dòng chi tiết tối đa 1 giây, thiếu Source/mã truy vết/kết quả/tên snapshot/IP/trình duyệt và chỉ chứa trạng thái. Kiểm tra tính duy nhất theo cả hai chiều trước khi đếm/phân trang. Cặp không rõ ràng, khác trạng thái, có metadata riêng, sự kiện mới và thao tác lặp hợp lệ vẫn hiện đầy đủ; không gộp chỉ vì cùng thời gian. Dòng chi tiết phải nằm trong khoảng ngày được lọc. Không xóa hoặc sửa bản ghi gốc MongoDB.
- MongoDB tự tổng hợp, sắp xếp và phân trang qua `$unionWith`/`$facet`, đếm toàn bộ bản ghi phù hợp. Không còn giới hạn 5.000 bản ghi mỗi nguồn hay tải toàn bộ lịch sử vào bộ nhớ ứng dụng. Thứ tự khi trùng thời gian được quyết định bởi nguồn và ID.
- Bộ lọc ngày dùng ngày Việt Nam UTC+7, ngày kết thúc bao gồm cả ngày đã chọn. Có bộ lọc thanh toán và khiếu nại/phạt nguội.
- Giao diện hiển thị cả Trước/Sau, định dạng số tiền VND và mở chi tiết nguồn/kết quả/mã truy vết/IP/trình duyệt. Thiếu dữ liệu trước thay đổi được ghi rõ; chỉ hiện kết quả nếu bản ghi có Succeeded/Failed, không tự suy ra kết quả log cũ. Ghi chú hợp đồng mới được lưu JSON; ghi chú cũ dạng `{ ContractNumber = ..., Version = ... }` được dịch nhãn khi hiển thị. Khi còn sự kiện trong hàng đợi hoặc chưa import, trang nêu rõ số sự kiện toàn hệ thống đang chờ đồng bộ.
- Tên cũ chưa được lưu theo thời điểm thao tác chỉ có thể tra từ tài khoản hiện tại; không tự nhận đó là tên lịch sử chính xác. Bản ghi nhập cũ không được tự gán kết quả thành công.

## Lưu giữ

Initializer bỏ TTL theo thời gian trên bốn collection audit, đồng thời giữ/tạo index thời gian để truy vấn. Index TTL cũ được bỏ theo đúng tên index; không xóa collection hoặc dữ liệu. Không thay đổi TTL của chat, thông báo, thời tiết hay các loại log khác. Dữ liệu đã bị TTL xóa từ trước không thể khôi phục bằng thay đổi này.

## Triển khai và kiểm thử

1. MongoDB cần hỗ trợ `$unionWith` (4.4 trở lên); tài khoản ứng dụng cần quyền ghi/đọc audit và quản lý index theo cơ chế initializer hiện có.
2. Áp dụng migration `20261007142124_AddMongoAuditOutbox` trước khi chạy API/worker mới. Xem [SQL xem trước](audit-outbox-migration.sql). Migration chỉ thêm hàng đợi và index, không sửa số dư hoặc sổ giao dịch. Script không idempotent.
3. Kiểm tra hàng đợi giảm sau khi MongoDB hoạt động, và thử tạm ngắt MongoDB trên môi trường thử nghiệm. Không coi sự kiện mới đã hiện trên trang trước khi worker chuyển thành công.
4. Không rollback/drop bảng hàng đợi khi còn sự kiện chưa giao. Đối soát và xử lý backlog trước khi rollback.

Các test EF InMemory kiểm tra nội dung trước–sau, ID được sinh, snapshot tên, retry, import, chuẩn hóa nguồn lịch sử và pipeline phân trang. Test trình duyệt dùng API giả lập để kiểm tra chi tiết, cảnh báo đồng bộ và liên kết.

Kết quả kiểm tra: 320 kiểm thử backend liên quan đạt, 9 kiểm thử tích hợp được skip vì thiếu kết nối test; 5 kiểm thử giao diện và TypeScript đạt. Sau kiểm tra lại giá trị khóa được sinh và phiên bản hợp đồng, 56 kiểm thử audit/hợp đồng liên quan tiếp tục đạt. Build đạt và EF xác nhận model khớp migration. SQL xem trước chỉ tạo bảng hàng đợi cùng hai index, không có cập nhật tiền.

Đợt chỉnh hiển thị trùng nhật ký hợp đồng: 64 kiểm thử audit/hợp đồng đạt, 4 kiểm thử tích hợp được skip vì thiếu kết nối test; TypeScript và 6 kiểm thử giao diện đạt. Test MongoDB bổ sung kiểm tra cặp một–một, thao tác lặp, cặp mơ hồ theo cả hai chiều, trạng thái/hành động khác nhau, metadata riêng, phân trang sau tổng hợp và ranh giới ngày. Chưa chạy các tình huống này trên MongoDB thật vì chưa có `AUDIT_TEST_MONGO`.

Kiểm thử transaction/rollback trên PostgreSQL yêu cầu `MONEY_TEST_POSTGRES`; kiểm thử MongoDB thực, phân trang hơn 5.000 dòng và retry yêu cầu `AUDIT_TEST_MONGO`. Chúng dùng schema/database ngẫu nhiên tách riêng, không dùng dữ liệu nghiệp vụ đang vận hành. Khi thiếu kết nối test, các test này được skip; không được coi kết quả InMemory là xác nhận rollback hoặc aggregation trên database thực.

Đợt sửa này không áp dụng migration, không thay đổi index MongoDB thật và không gọi ngân hàng.
