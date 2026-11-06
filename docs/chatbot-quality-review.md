# Chatbot: context, kiểm chứng câu trả lời và độ mượt giao diện

Ngày kiểm tra: 03/11/2026. Đây là bản cải thiện trên source hiện có; không phải chứng nhận mọi input đều đúng, không fine-tune trọng số model và không tự bật rollout V3.

## Những lỗi đã tái hiện và sửa

| Nhóm | Trước sửa | Thay đổi |
|---|---|---|
| Nén context | Mất câu sửa điều kiện ở giữa hội thoại | Ưu tiên message gốc đang được `slotEvidence` tham chiếu; giữ tin mới nhất, báo số lượt khách bị lược bỏ. Không tóm tắt suy luận thành xác nhận. |
| Danh sách dài | Metadata giá cũ lớn có thể làm context lỗi kích thước | Lược thông tin hiển thị/giá lịch sử trước khi làm mất ID và thứ tự xe. Giữ phần cuối câu hỏi gần nhất. |
| Tham số công cụ | Model thật trả `mt`, `gasoline`, optional `null`; có lúc đặt nhiên liệu vào keyword | Chuẩn hóa mã catalog tại schema Python, bỏ optional null của read filter; kiểm tra kiểu/số/ID. Quy định rõ field cho từng thuộc tính, không dùng keyword thay filter. Unknown constraint bị từ chối, không bị âm thầm bỏ qua. |
| So sánh | Model thật chỉ tra mới một trong hai xe | Yêu cầu lấy thông tin hiện tại cho từng xe được so sánh. Tham chiếu cũ chỉ xác định danh tính. |
| Thông số bịa | Model thật tự trả quãng đường sạc dù catalog không có | Kiểm tra đại lượng trong output với tool hiện tại; repair tối đa một lần trong ngân sách chung rồi trả lời thiếu dữ liệu trung thực. Backend kiểm tra lại cùng nhóm đại lượng trên cả hai luồng. |
| Lọc chính sách | “phiên bản”, “phím”, “Hoàn Kiếm”, “hoàn toàn” bị coi là claim về phí/hoàn tiền | So khớp ranh giới từ và cụm từ chính sách. Các claim thực sự về phí, giấy tờ, cọc, hủy, hoàn tiền vẫn cần bằng chứng. |
| Giao dịch | Câu phủ định/câu hỏi bị coi là xác nhận thành công; trạng thái lịch sử lồng bên trong có thể chứng minh nhầm | Xét từng mệnh đề; chỉ đọc DTO trạng thái hiện tại. `isConfirmed=false` không được lấn át bằng status/attempt cũ. |
| Tra cứu lỗi | Model/fallback và UI có thể biến unavailable thành hết xe/không có khuyến mãi/đánh giá | Với toàn bộ tool unavailable, trả lời tất định không gọi completion model. Mixed policy vẫn không được chứng minh một catalog rỗng; giữ nguồn có ích, trả partial trung thực. Web/Mobile chỉ hiện thông báo lỗi của nhóm tài nguyên đó. |
| Gửi liên tiếp | Phản hồi lệch câu hỏi, polling cũ đưa tin hoàn tất về Queued | Web/Mobile ghép phản hồi theo request ID; terminal không lùi về pending. |
| Soạn tin | ACK muộn xóa câu mới có nội dung giống câu vừa gửi; bubble hiện lại animation | Chỉ xóa input lúc gửi; giữ DOM key từ bubble tạm đến ACK. |
| Đổi hội thoại | Hiển thị xe của cuộc cũ trong khi tải cuộc mới, mất bản nháp, response cũ có thể ghi đè | Xóa timeline cũ khi chọn, lưu nháp riêng trong bộ nhớ, chặn gửi khi tải, kiểm tra generation tại các callback. Không lưu thêm nháp vào localStorage. |
| Hiệu năng UI | Mỗi phím gõ dựng lại thẻ xe, textarea/khung chat chưa theo phần màn hình nhìn thấy | Memo từng message, callback ổn định, textarea tự giãn tối đa 120px, giữ vị trí đọc, dùng VisualViewport cho mobile. Tôn trọng reduced motion và IME. |

Các kiểm tra thông số chỉ bao phủ đại lượng đã khai báo (km, km/h, kWh, kW, hp/mã lực, chỗ, độ), không chứng minh toàn bộ ý nghĩa câu trả lời hoặc mọi thuộc tính giữa nhiều xe. Không thay thế kiểm chứng nghiệp vụ, quyền, quote và xác nhận của khách.

## Bằng chứng kiểm thử

- Backend: 255 test thuộc nhóm Assistant đạt; 30 test integration bị skip. Không coi các test skip là đã kiểm tra SQL/Mongo/Redis thật trong lần này.
- Python: 293 test context/planner/completion/agent/NLU và fallback đạt.
- Web: 79 ca Playwright đạt, một ca chỉ áp dụng mobile được skip ở desktop. API và realtime được mock; đây là kiểm tra UI, không phải giao dịch thật.
- Mobile: 90 test liên quan đạt; TypeScript đạt. Đây là test code, không phải thử trên điện thoại thật.
- Build Web và Backend đạt. Build Debug đầu tiên gặp file lock của API đang chạy; lần build cuối thành công sau khi process đó dừng. Không dừng service của người dùng để ép build. Không mở thêm server để chạy test và không chiếm cổng mới.
- VisualViewport được mô phỏng, screenshot đã kiểm tra; không tuyên bố đã thử bàn phím vật lý trên thiết bị.

## Đánh giá bằng model thật

Model đang cấu hình Admin được gọi trực tiếp bằng source Python mới với catalog/hội thoại giả lập. Không chạy tool nghiệp vụ, không đặt xe, không thanh toán, không ghi database. Đọc cấu hình bằng transaction read-only; key chỉ nằm trong bộ nhớ, không vào báo cáo.

- Baseline: `MoveVN-Python/docs/chat-quality-live-evaluation.json`: planner đạt 27/32; completion đạt 2/4 sau kiểm tra lại tiêu chí lỗi tra cứu. Bộ chấm đầu tính 3/4 do chưa nhận diện hết cách nói kết quả rỗng và chưa yêu cầu thông báo sự cố. Output gốc và verdict cũ vẫn lưu. Có lỗi thiếu dữ liệu so sánh, filter, bịa thông số và hai timeout.
- Kiểm tra lại các sửa đầu tiên: `chat-quality-live-recheck.json`. Giữ nguyên cả lỗi còn lại về nhiên liệu và timeout.
- Sau sửa hợp đồng routing filter: `chat-quality-filter-recheck.json`: 6/6 lượt chọn kiểm tra đạt, gồm lặp lại yêu cầu đổi sang xe xăng.
- Chạy lại toàn bộ sau sửa context/filter/specification: `chat-quality-final-evaluation.json`: 32/32 planner đạt; completion thực tế 3/4 sau kiểm tra thủ công phát hiện câu “không tìm thấy xe” trong outage bị bộ chấm đầu cho qua. Verdict được sửa bằng tiêu chí mới, giữ nguyên nội dung và `originalAutomatedPassed`.
- Sau sửa đường unavailable và tiêu chí chấm: `chat-quality-output-final.json`: công nghệ xe đạt; thiếu quãng đường và trạng thái thanh toán hết deadline model 22 giây; outage đạt với **0 model calls**. Đây là 2/4 ở lượt output cuối, không phải toàn bộ xanh. Hai timeout chưa chứng minh đã giải quyết độ ổn định provider; Backend vẫn có đường partial được kiểm thử riêng. Không gọi thêm model để lấy một kết quả đẹp hơn.

Các báo cáo giữ mọi lượt thử, không lấy kết quả retry để đổi baseline thành toàn bộ đạt. Đây là invariant của planner và một số câu output; chưa đo task completion thực tế, naturalness 4,3/5, p95 production hay mọi cách diễn đạt. Provider vẫn có thể timeout; chưa đủ cơ sở công bố chatbot hoàn hảo hoặc nâng rollout theo quality gate.

`scripts/evaluate_context.py --live` trả exit code 1 khi một ca sai hoặc chưa chạy đủ mẫu; không tính `tools:[]` + OUT_OF_SCOPE thành clarification đạt.

## Sử dụng bản mới

Restart Python trước, sau đó Backend, rồi tải lại Web. Python không chạy reload tự động ở thời điểm kiểm tra nên chỉnh source không đồng nghĩa process đang chạy đã nhận code mới. Không cần migration hoặc đổi cấu hình Admin cho các thay đổi này.
