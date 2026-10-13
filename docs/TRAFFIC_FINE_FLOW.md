# Luồng phạt nguội trên MoveVN

Phạt nguội là khoản xử phạt giao thông liên quan xe trong thời gian khách thuê, tách biệt với phụ phí trả trễ và bồi thường hư hại. Điều 10 của mẫu hợp đồng hiện có quy định trách nhiệm và phối hợp đối chiếu. Tính năng này ghi nhận hồ sơ, phản hồi và chứng từ; không kết nối cơ sở dữ liệu xử phạt hay tự kết luận hiệu lực pháp lý của thông báo.

## Quy trình đã triển khai

1. Chủ xe hoặc khách của booking tạo hồ sơ loại **Phạt nguội** trong trang **Tranh chấp**. Booking phải đang thuê, đang trả, đã trả hoặc đã hoàn tất. Không áp dụng giới hạn báo hư hại 48 giờ.
2. Bắt buộc cung cấp số thông báo/biên bản, đơn vị thông báo, biển số, thời điểm vi phạm, số tiền nguyên VND, hạn xử lý và 1–6 ảnh thông báo. Biển số phải khớp xe của booking. Các ảnh phải được upload với token thuộc người gửi.
3. Nhân viên/quản trị kiểm tra thông báo, số tiền, người liên quan và thời gian bàn giao. Giờ bắt đầu ưu tiên lịch sử xác nhận nhận xe; giờ kết thúc ưu tiên giờ trả thực tế trong biên bản. Khi thiếu giờ thực tế, giao diện ghi rõ sử dụng giờ dự kiến/biên bản và nhân viên phải đối chiếu thêm bằng chứng. Không cho xác minh nếu thời điểm vi phạm nằm ngoài khoảng đối chiếu.
4. Khách phản hồi: **đồng ý trách nhiệm** chuyển sang chờ chứng từ; **phản đối** phải có lý do và chuyển lại chờ nhân viên đối chiếu. Cả hai thao tác đều không ghi nhận đã thanh toán.
5. Xử lý theo một trong hai hình thức dưới đây. Hồ sơ chỉ ghi nhận hoàn tất sau khi nhân viên/quản trị duyệt chứng từ.

| Hình thức | Điều kiện | Điều kiện hoàn tất |
|---|---|---|
| Khách tự nộp phạt | Khách thanh toán cho cơ quan xử lý, gửi biên lai, ngày thanh toán, mã giao dịch và đúng toàn bộ số tiền hồ sơ | Nhân viên/quản trị đối chiếu và duyệt biên lai |
| Hoàn trả khoản chủ xe đã ứng | Chỉ chủ xe được khởi tạo hình thức này; phải có ngày chủ xe đã nộp và biên lai nộp đầy đủ tiền phạt. Khách gửi chứng từ hoàn trả | Chủ xe xác nhận đã nhận đủ tiền đối với chứng từ đang chờ, rồi nhân viên/quản trị đối chiếu và duyệt |

Chứng từ bị từ chối giữ nguyên trong lịch sử, kèm người kiểm tra, thời điểm và lý do. Khách được gửi chứng từ mới; chứng từ cũ không bị ghi đè. Xác nhận chủ xe cho chứng từ cũ không áp dụng cho lần gửi lại.

## Trạng thái và ngoại lệ

`Submitted → AwaitingCustomerResponse → AwaitingPayment → PaymentProofSubmitted → Resolved`.

- Khách phản đối: `AwaitingCustomerResponse → ResponsibilityDisputed → AwaitingCustomerResponse` sau khi nhân viên đối chiếu lại; hoặc nhân viên từ chối hồ sơ có lý do.
- Chứng từ không đạt: `PaymentProofSubmitted → AwaitingPayment`. Không đóng hồ sơ.
- Sai booking, sai người thuê hoặc thông báo không phù hợp: nhân viên/quản trị ghi rõ lý do và chuyển `Rejected`. Từ chối hồ sơ trên MoveVN không có nghĩa cơ quan nhà nước đã hủy tiền phạt.
- Khi có chứng từ đang chờ, phải xử lý chứng từ trước khi từ chối hồ sơ.
- Hồ sơ chuyển quản trị chỉ quản trị được tiếp tục xác minh/duyệt/từ chối. Hai bên có thể chuyển quản trị qua chức năng khiếu nại hiện có.
- Các API ra quyết định, chấp nhận kết quả, xác nhận quyết toán và cưỡng chế đóng tranh chấp thông thường đều bị chặn đối với phạt nguội, kể cả hồ sơ cũ.
- Mọi thao tác yêu cầu `ExpectedVersion`; phiên dữ liệu cũ phải tải lại. EF concurrency token ngăn hai phiên ghi đè cùng hồ sơ. Các thay đổi hồ sơ, chứng từ, trạng thái tranh chấp và audit được lưu trong cùng transaction SQL.
- Chống trùng theo đơn vị thông báo, số thông báo và biển số đã chuẩn hóa; có unique index ở database để chặn tạo đồng thời. Các thông báo khác nhau có thể có hồ sơ riêng cho cùng booking. Hồ sơ đã bị từ chối cho phép lập lại sau khi sửa sai.

## Dòng tiền

Trong phiên bản này, việc nộp phạt/hoàn trả diễn ra ngoài MoveVN. Hệ thống chỉ theo dõi chứng từ được kiểm tra thủ công, không có webhook xác nhận tiền phạt và không thu tiền phạt qua PayOS hoặc ví.

Không mở lại escrow đã giải ngân; không thu hồi thu nhập chủ xe; không tự trừ ví khách; không ghi tiền phạt thành doanh thu hệ thống. Phạt nguội không chặn hoàn tất checkout hoặc giải ngân cọc. Tranh chấp hư hại/thanh toán khác vẫn giữ các điều kiện chặn hiện có. Các chi phí bổ sung khác ngoài toàn bộ tiền phạt chưa được thu trong hồ sơ này; không tự cộng vào số tiền phạt.

## Thông báo và truy vết

- Thông báo **InApp** cho hai bên và nhân viên/quản trị khi tạo, xác minh, phản hồi, gửi chứng từ, chủ xe xác nhận nhận tiền, duyệt hoặc từ chối.
- Thông báo có URL mở đúng hồ sơ theo vai trò. Việc khách đọc hoặc bấm thông báo không thay đổi trạng thái thanh toán.
- Worker quét mỗi 15 phút, nhắc hồ sơ đã xác minh sẽ đến hạn trong 24 giờ hoặc đã quá hạn, bao gồm chứng từ đang chờ nhân viên duyệt. Khóa chống gửi trùng theo hồ sơ/phiên bản/ngày Việt Nam/người nhận. Không tự phạt thêm tiền hoặc tự đóng khi quá hạn.
- Audit SQL nằm trong **Lịch sử thao tác** của hồ sơ: người thực hiện, vai trò, thời điểm, trạng thái/phiên bản trước và sau, thông tin chứng từ và kết quả duyệt. Không thay thế lịch sử này bằng thông báo.
- Danh sách hỗ trợ lọc loại phạt nguội và trạng thái riêng, hiển thị số tiền/hạn xử lý.

## Dữ liệu cũ và triển khai

Migration `20261007115641_AddTrafficFineWorkflow` tạo `TrafficFineCases`, `TrafficFinePaymentProofs`, cờ `Disputes.is_traffic_fine` và các ràng buộc. Migration phân loại các hồ sơ phạt nguội cũ từ `Reports`, không tự tạo thông báo, biên lai hay trạng thái đã nộp phạt.

Hồ sơ cũ giữ nguyên lịch sử và có cảnh báo chưa đủ dữ liệu theo luồng mới. Nếu cần theo dõi tiếp, lập hồ sơ mới có đầy đủ thông báo và chứng từ. Trạng thái `Resolved` của dữ liệu cũ không được coi là bằng chứng đã nộp phạt. Việc rollback migration có thể bị chặn bởi unique index cũ khi một booking đã có nhiều hồ sơ đang mở; cần đối soát trước khi rollback, không xóa chứng từ để ép rollback.

Áp dụng migration theo quy trình triển khai của dự án **trước khi chạy API/worker mới**. SQL xem trước nằm ở [traffic-fine-migration.sql](traffic-fine-migration.sql), chỉ gồm bước từ `HardenCheckoutRevisions` đến `AddTrafficFineWorkflow`, không idempotent. Chưa áp dụng migration vào database thật trong đợt sửa này.

## Kiểm tra

Bộ `TrafficFineWorkflowTests` kiểm tra hai hình thức, phản đối trách nhiệm, từ chối/gửi lại chứng từ, quyền người dùng, số tiền và ngày không hợp lệ, hồ sơ trùng, sai khoảng thuê, chống phiên dữ liệu cũ và ghi đè đồng thời, nhắc hạn, các đường đóng hồ sơ cũ và việc ví/escrow không thay đổi. Test database dùng EF InMemory cho hành vi và metadata Npgsql cho ràng buộc; chưa thay thế kiểm thử transaction/unique index trên PostgreSQL thực.

Kết quả: 110 kiểm thử backend thuộc nhóm phạt nguội/tranh chấp/checkout/ví booking và 7 kiểm thử giao diện đạt; build backend và `npm run check` đạt, EF xác nhận model khớp migration. Kiểm thử trình duyệt `traffic-fine-ui.spec.ts` dùng toàn bộ API giả lập, kiểm tra tạo hồ sơ và biên lai riêng của chủ xe, khách đồng ý/gửi chứng từ, quản trị duyệt, xác nhận nhận tiền và chặn duyệt trước xác nhận, yêu cầu bổ sung bằng chứng/chuyển quản trị, bộ lọc và hồ sơ cũ. Không gọi ngân hàng hay cơ quan xử lý thật.
