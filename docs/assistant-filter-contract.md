# Bộ lọc chatbot: chuẩn hóa và kiểm tra theo lớp

Lỗi không tìm thấy xe dù có dữ liệu xuất phát từ nhiều lớp hiểu bộ lọc khác nhau.
`VehicleSearchValues` là nơi chuẩn hóa giá trị catalog dùng chung cho public
search và các bộ lọc do chatbot cung cấp. Model vẫn hiểu câu tự nhiên; danh sách
alias chuẩn hóa giá trị đã trích xuất, không phân loại hội thoại theo câu mẫu.
Validator chỉ bác diễn giải khi có bằng chứng mâu thuẫn rõ ràng, ví dụ nói "chạy dầu"
nhưng model chọn Gasoline. Cách nói mới không bị bác chỉ vì thiếu trong danh sách
alias. Nếu đề xuất mới chưa đủ bằng chứng để thay tiêu chí đang xác nhận, chatbot
hỏi lại thay vì âm thầm tìm bằng tiêu chí cũ.

## Luồng xử lý

1. Planner/NLU phân biệt tra cứu xe, chính sách và sở thích mềm. Nhiên liệu, hộp
   số, số chỗ, kiểu dáng, khu vực, ngân sách và thời gian có trường riêng.
2. State reducer chỉ nhận thay đổi có bằng chứng từ lượt người dùng; chuẩn hóa
   alias trước khi kiểm tra bằng chứng. Đổi nhiên liệu/hộp số giữ các tiêu chí khác.
3. Public search chuẩn hóa cùng một cách cho dữ liệu từ model và caller: enum,
   khoảng trắng/dấu/hoa thường, bộ giá trị, số chỗ, ID, sắp xếp và thời gian.
4. Vector search nhận bộ lọc catalog đã chuẩn hóa giống public SQL. Python kiểm
   tra lại đầu vào và lọc trước rerank. Giá theo chuyến và lịch trống vẫn do backend
   kiểm tra với pricing/availability thật, không dùng giá nền để suy ra giá chuyến.
5. Giá trị không nhận diện được hoặc khoảng giá/ngày sai được báo cần làm rõ;
   không biến lỗi bộ lọc thành "không có xe". Lỗi tra cứu không phải kết quả rỗng.

## Những khác biệt phải giữ

- Automatic gồm Automatic/CVT/DCT; yêu cầu CVT hoặc DCT cụ thể giữ nguyên.
- Electric, Hybrid và Plug-in Hybrid là các loại riêng biệt.
- Đúng 5 chỗ khác ít nhất 5 chỗ. State lưu kiểu so khớp trong metadata bằng chứng
  `ExactSeats`/`MinimumSeats`; câu tiếp nối không nhắc lại số chỗ giữ metadata đó.
- Date-only dùng giờ duyệt catalog 08:00 Việt Nam; ISO có offset giữ đúng thời
  điểm. Thiếu một đầu ngày thuê không được giả định xe đang trống hoặc đang bận.
- Tỉnh/quận được so với catalog, hỗ trợ dấu, tên rút gọn phổ biến và tên viết liền.
  Quận 1 không khớp nhầm Quận 10. Không tự sáng tác địa điểm hay tọa độ.
- Rộng rãi/êm/đi gia đình/hành lý ở semantic query cho embedding; không tự suy ra
  7 chỗ, SUV hoặc một model cụ thể nếu người dùng chưa chọn.
- Chỉ booking/quote đã xác nhận mới tạo nghĩa vụ thanh toán; các thay đổi ở đây
  là tìm kiếm và duyệt xe, không thay đổi booking.

## Test theo phase

1. Chuẩn hóa đơn trường: `VehicleSearchValuesTests`, Python
   `tests/test_vehicle_filter_values.py`.
2. SQL/vector cùng tiêu chí, ngày/giá và trạng thái hiển thị:
   `PublicVehicleSearchTests`, `AssistantToolsTests`.
3. Đổi tiêu chí, bỏ tiêu chí, ngôn ngữ và khôi phục lỗi:
   `AssistantStateReducerV3Tests`, `AssistantResponseRecoveryTests`,
   `AssistantBilingualTests`.
4. Kiểm tra model thật bằng dữ liệu hội thoại giả, không mở server/ghi hội thoại:
   trong repo Python chạy
   `.\.venv\Scripts\python.exe scripts/check_vehicle_filter_language.py` và
   `scripts/check_vehicle_followup_routing.py`.

Test backend có thể dùng `dotnet test --artifacts-path` tới thư mục tạm để không
đụng DLL của backend người dùng đang chạy. Không mở thêm server để test.

Khởi động lại backend và Python sau khi cập nhật để áp dụng đồng bộ schema tool,
normalizer và prompt. Các bài live là mẫu đánh giá, không bảo đảm mọi cách diễn
đạt tự nhiên đều được hiểu đúng; mở rộng fixture khi gặp ca thực tế mới.
