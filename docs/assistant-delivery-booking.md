# Giao xe trong Đặt xe nhanh của chatbot

## Nguyên nhân và thay đổi

Booking thường đã có `DeliveryPricing` (Haversine, bán kính miễn phí, đơn giá/km, phạm vi tối đa), nhưng `BookingDraftService.QuoteAsync` chặn mọi draft chọn delivery. Form chat trước đây chỉ lưu địa chỉ text, không lưu tọa độ. Khi tạo booking từ chat cũng chưa chuyển tọa độ sang `CreateBookingRequest`.

- `DeliveryPricing.ResolveAsync` dùng chung cho booking thường và báo giá chat: ưu tiên từng giá trị riêng của xe, fallback cấu hình Admin hiện có. Không tạo bảng phí mới hoặc đổi cấu hình phí.
- Giao xe trong chat dùng AddressAutocomplete của booking, lấy tọa độ từ chi tiết địa điểm. Nhập/sửa text làm mất tọa độ cũ; phản hồi địa điểm cũ trả về muộn không được ghi đè địa chỉ mới. Khi lưu một địa chỉ mới, gửi cả cặp tọa độ kể cả khi một trục không đổi.
- Có thể chọn điểm trả khác điểm nhận; dùng cùng kiểm tra bán kính. Phí vẫn tính theo điểm nhận như booking thường.
- Báo giá tính tiền thuê → giảm theo thời gian/khuyến mãi → cộng phí giao → tính cọc. Thẻ xác nhận Web/Mobile hiển thị phí, khoảng cách và địa chỉ giao/trả, không ghi nhầm “nhận tại chủ xe”.
- Confirm kiểm tra lại phí, điều kiện và tọa độ; policy giao xe nằm trong fingerprint. Phí/điều kiện đổi thì cấp quote/token mới. Tạo booking vẫn đi qua BookingService, kiểm tra expected total/deposit và receipt/idempotency hiện có.
- `pricing.quote` và `promotions.validate` đọc lại địa điểm đã chọn từ draft thuộc người dùng. AI không cần và không được tự điền tọa độ. Đề xuất địa chỉ mới làm mất hiệu lực tọa độ cũ, không sửa draft chỉ để tra giá.
- Self pickup được server gắn cờ nội bộ để dùng đúng địa chỉ/vị trí xe và không thu phí giao. Cờ có JsonIgnore, JSON từ client không thể bật để miễn phí giao cho địa chỉ tùy ý.
- Tọa độ giao/trả không được gửi vào context model; draft/quote giữ shape JSON tương thích các trường cũ. Không cần migration.

Xe chưa có vị trí vẫn giữ cách xử lý cũ trong booking thường; chat không gọi một khoảng cách chưa biết là giao miễn phí. Chat yêu cầu chọn xe có vị trí hoặc nhận tại chủ xe trong trường hợp đó.

## Kiểm thử

- Tái hiện trước sửa: draft delivery với địa chỉ/tọa độ hợp lệ không thể prepare; đọc quote tiếp trong chat mất phí giao đã chọn. Test này thất bại trước sửa.
- Backend: 286 test liên quan Assistant/DeliveryPricing/SponsorObligationBookingIntegration đạt, 30 test integration cần hạ tầng riêng bị skip.
- Có ca phí theo cấu hình Admin/xe, miễn phí, khuyến mãi không giảm phí giao, tọa độ được chuyển đúng sang booking, token replay không tạo trùng, thay đổi phí/policy, điểm nhận/trả vượt bán kính, thiếu vị trí xe và địa chỉ text bị sửa.
- Web: 83 ca desktop/mobile qua; một ca chỉ dành mobile được skip ở desktop. Có luồng chọn địa chỉ → phí/tổng/cọc → xác nhận, nhập tay không tọa độ, sửa địa chỉ và phản hồi chi tiết địa điểm đến muộn.
- Mobile: 92 test liên quan qua, TypeScript qua; Python: 294 test liên quan qua, có kiểm tra không đưa tọa độ vào model.
- Build Web/Backend qua; đã xem screenshot báo giá ở desktop/mobile. Các test dùng dữ liệu giả lập; không tạo booking hoặc thanh toán thật, không gọi model để tính phí và không mở thêm server.

## Nạp code

Restart Python trước để áp dụng bộ lọc tọa độ, sau đó rebuild/restart Backend, tải lại Web hoặc cập nhật Mobile. Khi có nhiều API/worker, cập nhật reader Backend trước khi client gửi các trường địa điểm mới. Các process người dùng đang chạy được giữ nguyên trong lúc sửa.
