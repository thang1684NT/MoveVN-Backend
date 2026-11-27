# Cải thiện hội thoại và khả năng trả lời dự phòng

## Phase 1: Hiểu cách nói và lượt hỏi tiếp

`MoveVN-Python/app/services/rental_semantics.py` cung cấp hướng dẫn chung cho NLU,
planner và agent: sửa một tiêu chí, phủ định, bỏ giới hạn, câu trả lời ngắn theo câu
hỏi đang chờ, sở thích mềm và câu hỏi nhiều ý. Đây là hướng dẫn và ví dụ trong
prompt, không phải fine-tune hay thêm chính sách giả vào database.

Test với fixture `tests/fixtures/vehicle_followup_routing.json` trong repo Python.
Chạy `scripts/check_vehicle_followup_routing.py` với runtime đang cấu hình. Các
bài live dùng hội thoại giả, không tạo booking hoặc ghi dữ liệu hội thoại.

## Phase 2: Câu trả lời phù hợp với ngữ cảnh

`assistant_voice.py` dùng chung cho completion, policy và native agent. Trả lời trực
tiếp bằng mình/bạn, hạn chế lời chào lặp và thuật ngữ nội bộ; hỏi một thông tin cần
thiết thay vì hỏi lại toàn bộ. Mọi khẳng định nghiệp vụ vẫn cần dữ liệu.

Luồng catalog nhanh dùng `AssistantCatalogCopy` để nói đúng các tiêu chí đã áp
dụng (số chỗ, nhiên liệu, hộp số, kiểu xe). Không gọi thêm model để thay câu mở đầu.
Giá và thông số vẫn hiển thị trên thẻ xe. Không suy ra lịch trống từ catalog.

`scripts/check_assistant_response_voice.py` trong repo Python in câu trả lời từ
model thật với dữ liệu giả có kiểm soát. Đọc thủ công để đánh giá giọng văn; các
assertion chỉ kiểm tra ràng buộc sự thật, không chấm tính tự nhiên của văn phong.

## Phase 3: Khôi phục khi phần sinh câu trả lời lỗi

Nếu completion trả sai định dạng, vượt kích thước hoặc provider từ chối, backend
giữ kết quả tra cứu đã có và trả câu dự phòng với outcome `partial`. Lỗi nguồn
trích dẫn hoặc xung đột chính sách vẫn bị kiểm tra riêng.

Guard lịch trống phân biệt “để kiểm tra xe còn trống” với “xe còn trống”. Chỉ bỏ
cụm mô tả thao tác kiểm tra; một khẳng định độc lập phía sau vẫn cần bằng chứng.
Python và backend có regression cho cả hai phía của ranh giới này.

Khởi động lại backend và Python để nạp prompt và logic mới. Không cần mở server
phụ để chạy unit/integration test; test .NET có thể dùng `--artifacts-path` vào thư
mục tạm. Timeout/quota từ nhà cung cấp vẫn có thể xảy ra; fixture không bảo đảm
mọi cách diễn đạt đều được model hiểu đúng.
