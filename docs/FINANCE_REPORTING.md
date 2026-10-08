# Quản lý tài chính và danh sách đối chiếu

Trang `/admin/finance` và `/staff/finance` dùng chung khoảng ngày cho số tổng, biểu đồ và danh sách. Có ngày, tuần, tháng, quý, năm, kỳ trước/kỳ sau và khoảng ngày tùy chọn. Tuần bắt đầu thứ Hai; quý theo lịch (tháng 1–3, 4–6, 7–9, 10–12). Ngày được tính theo UTC+7: từ 00:00 ngày đầu đến trước 00:00 ngày sau ngày cuối. Nút “Nhóm biểu đồ theo” chỉ thay cách gộp các điểm trong cùng khoảng ngày.

## Các ô tổng tiền và danh sách

| Mục | Nguồn số liệu | Ngày dùng để lọc |
| --- | --- | --- |
| Phí nền tảng đã thu | Bút toán `PlatformFeeRevenue` đã `Completed`; tách riêng phí từ hủy booking | Ngày ghi nhận bút toán |
| Cọc đang tạm giữ | Booking hiện `Held`, chưa quyết toán; dùng `EscrowAmount` thực giữ | Ngày nhận cọc `EscrowHeldAt`, bản ghi cũ thiếu trường này dùng ngày tạo |
| Đã chi ngân hàng | Yêu cầu rút/chi tự động đã `Completed` | Ngày hoàn tất `ProcessedAt`; bản ghi cũ thiếu dùng ngày tạo |
| Giao dịch ví | Từng bút toán đã `Completed`, giữ nguyên dấu tiền vào/ra | Ngày ghi nhận bút toán |
| Tiền về ví chủ xe | Bút toán `BookingEarning` đã `Completed`, gồm thu nhập khi hoàn tất và bồi thường khi hủy | Ngày ghi nhận bút toán |
| Tiền hoàn vào ví | Bút toán `Refund` đã `Completed` | Ngày ghi nhận bút toán |
| Booking đã hủy | Booking `Cancelled`, số tiền chia được lưu lúc xử lý hủy | Ngày quyết toán cọc, hoặc ngày cập nhật nếu chưa có quyết toán |

Nhấn ô tổng tiền sẽ chọn danh sách tương ứng. Danh sách có phân trang, tìm theo tên/mã, liên kết tới booking, người dùng, ví hoặc yêu cầu rút tiền. Giao dịch ví có thêm lọc loại giao dịch. Tổng danh sách tính trên toàn bộ kết quả sau lọc, không chỉ trang đang hiển thị.

“Cọc đang tạm giữ” là cọc **nhận trong kỳ và hiện vẫn đang giữ**, không phải số dư giữ tại cuối một kỳ trong quá khứ. Trang cũng hiển thị tổng tiền cọc hiện giữ trên toàn hệ thống để nhận biết các khoản nhận từ kỳ cũ.

Phí đã thu là doanh thu được ghi nhận, không phải số dư còn lại của ví hệ thống. Tiền về ví chủ xe/khách chưa đồng nghĩa tiền đã chuyển ra ngân hàng. Tổng giá trị giao dịch ví là tổng trị tuyệt đối các bút toán; chuyển nội bộ 100.000đ có thể có hai bút toán -100.000đ/+100.000đ, làm giá trị ghi sổ tăng 200.000đ dù chỉ chuyển một khoản 100.000đ.

## Cọc khi hoàn tất và khi hủy

Khi hoàn tất và được quyết toán: cọc thực thu trừ phí nền tảng về ví chủ xe. Phí được giới hạn không vượt số cọc thực giữ. Cọc đảm bảo và phần tiền thuê còn lại được hai bên thanh toán riêng.

Khách hủy trước giờ nhận xe: ít nhất 7 ngày hoàn 100%; từ 3 đến dưới 7 ngày hoàn 50%; dưới 3 ngày hoàn 0%. Phần cọc bị giữ lại chia 10% phí nền tảng và 90% về ví chủ xe. Hủy do chủ xe hoặc khách không có lỗi được xử lý theo luồng hoàn đủ cọc. Booking chưa thu cọc không tạo doanh thu hay tiền bồi thường từ cọc.

Ví dụ cọc thực thu 100.000đ:

| Mức hoàn | Hoàn khách | Hệ thống nhận | Chủ xe nhận |
| --- | ---: | ---: | ---: |
| 100% | 100.000đ | 0đ | 0đ |
| 50% | 50.000đ | 5.000đ | 45.000đ |
| 0% | 0đ | 10.000đ | 90.000đ |

Danh sách hủy hiển thị khoản phân chia đã lưu, không tính lại theo giá thuê hiện tại hoặc mức cọc trên báo giá. Phí nền tảng trên ô tổng được lấy từ bút toán thực ghi nhận, không lấy mức phí dự kiến của booking chưa quyết toán.

## Kiểm tra và triển khai

Các kiểm tra bao gồm mốc ngày UTC+7, tuần thứ Hai, đầu năm, quý, phân trang, dấu tiền, ngày hoàn tất chi ngân hàng, bút toán chưa hoàn tất, cọc thực giữ và phân chia khi hủy. Cần khởi động lại API để dùng endpoint mới `/api/admin/finance/details` và tham số `from/to` trên tổng quan. Thay đổi này không cần migration mới.
