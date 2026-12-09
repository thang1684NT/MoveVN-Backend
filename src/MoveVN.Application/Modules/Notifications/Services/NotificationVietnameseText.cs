using System.Text.RegularExpressions;

namespace MoveVN.Application.Modules.Notifications.Services;

/// <summary>
/// Presents previously saved system templates in Vietnamese without rewriting history or user input.
/// Only exact, known templates for the corresponding notification type are eligible.
/// </summary>
public static class NotificationVietnameseText
{
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record Template(string Type, string LegacyTitle, string Title, string LegacyBody, string Body, string EnTitle, string EnBody)
    {
        public Regex LegacyPattern { get; } = BuildPattern(LegacyBody);
        public Regex ModernPattern { get; } = BuildPattern(Body);
    }

    private static readonly Template[] Templates =
    [
        new("DriverLicenseExpiry", "GPLX đã hết hạn", "GPLX đã hết hạn", "GPLX của bạn đã hết hạn ngày {0}. Vui lòng cập nhật GPLX mới trước khi đặt xe cho loại xe tương ứng.", "GPLX của bạn đã hết hạn ngày {0}. Vui lòng cập nhật GPLX mới trước khi đặt xe cho loại xe tương ứng.", "Driver's license expired", "Your driver's license expired on {0}. Please update your license before booking the corresponding vehicle type."),
        new("DriverLicenseExpiry", "GPLX sắp hết hạn", "GPLX sắp hết hạn", "GPLX của bạn có giá trị đến {0}. Vui lòng gia hạn và cập nhật GPLX để tiếp tục đặt xe sau ngày này.", "GPLX của bạn có giá trị đến {0}. Vui lòng gia hạn và cập nhật GPLX để tiếp tục đặt xe sau ngày này.", "Driver's license expiring soon", "Your driver's license is valid until {0}. Please renew and update your license to continue booking after this date."),
        new("VehicleListingModeration", "Có xe mới chờ duyệt", "Có xe mới chờ duyệt", "Chủ xe vừa đăng xe {0}. Vui lòng kiểm tra và duyệt đăng.", "Chủ xe vừa đăng xe {0}. Vui lòng kiểm tra và duyệt đăng.", "New vehicle awaiting approval", "An owner has submitted vehicle {0}. Please review and approve the listing."),
        new("VehicleListingModeration", "Xe đã cập nhật, cần duyệt lại", "Xe đã cập nhật, cần duyệt lại", "Xe {0} đã được chủ xe cập nhật. Vui lòng kiểm tra và duyệt lại.", "Xe {0} đã được chủ xe cập nhật. Vui lòng kiểm tra và duyệt lại.", "Updated vehicle awaiting review", "The owner has updated vehicle {0}. Please review the listing again."),
        new("Booking", "Booking moi can xu ly", "Booking mới cần xử lý", "{0}: Khach hang vua gui yeu cau dat xe.", "{0}: Khách hàng vừa gửi yêu cầu đặt xe.", "New booking needs processing", "{0}: A customer has just sent a booking request."),
        new("Booking", "Booking da duoc duyet", "Booking đã được duyệt", "{0} da duoc chu xe duyet. Vui long xac nhan tien coc.", "{0} đã được chủ xe duyệt. Vui lòng xác nhận tiền cọc.", "Booking approved", "{0} has been approved by the car owner. Please confirm your deposit."),
        new("Booking", "Booking da duoc duyet", "Booking đã được duyệt", "{0} da duoc chu xe duyet.", "{0} đã được chủ xe duyệt.", "Booking approved", "{0} has been approved by the car owner."),
        new("Booking", "Booking da bi tu choi", "Booking đã bị từ chối", "{0} da bi chu xe tu choi. Ly do: {1}", "{0} đã bị chủ xe từ chối. Lý do: {1}", "Booking rejected", "{0} was rejected by the car owner. Reason: {1}"),
        new("Booking", "Chuyen di da hoan thanh", "Chuyến đi đã hoàn thành", "{0}: Chu xe da xac nhan hoan thanh chuyen di.", "{0}: Chủ xe đã xác nhận hoàn thành chuyến đi.", "Trip completed", "{0}: The car owner has confirmed the trip is complete."),
        new("Booking", "Hoan thanh booking thanh cong", "Hoàn thành booking thành công", "{0}: Ban da xac nhan hoan thanh chuyen di. Tien trong escrow da duoc quyet toan.", "{0}: Bạn đã xác nhận hoàn thành chuyến đi. Tiền trong escrow đã được quyết toán.", "Booking completed successfully", "{0}: You have confirmed the trip is complete. The escrow funds have been settled."),
        new("Booking", "Booking đã tự động bị hủy", "Booking đã tự động bị hủy", "{0}: Khach hang khong thanh toan tien coc dung han. He thong tu dong huy booking.", "{0}: Khách hàng không thanh toán tiền cọc đúng hạn. Hệ thống tự động hủy booking.", "Booking automatically cancelled", "{0}: The customer did not pay the deposit on time. The system has automatically cancelled the booking."),
        new("OwnerApplication", "Ho so chu xe da duoc duyet", "Hồ sơ chủ xe đã được duyệt", "Ho so chu xe cua ban da duoc nhan vien duyet. Vui long lam moi dang nhap neu chua thay vai tro moi.", "Hồ sơ chủ xe của bạn đã được nhân viên duyệt. Vui lòng đăng nhập lại nếu chưa thấy vai trò mới.", "Owner application approved", "Your owner application has been approved by our staff. Please log in again if you do not see your new role yet."),
        new("OwnerApplication", "Ho so chu xe da duoc duyet", "Hồ sơ chủ xe đã được duyệt", "Ban da tro thanh chu xe tren MoveVN. Vui long lam moi dang nhap neu chua thay vai tro moi.", "Bạn đã trở thành chủ xe trên MoveVN. Vui lòng đăng nhập lại nếu chưa thấy vai trò mới.", "Owner application approved", "You are now a car owner on MoveVN. Please log in again if you do not see your new role yet."),
        new("OwnerApplication", "Ho so chu xe bi tu choi", "Hồ sơ chủ xe bị từ chối", "Ho so chu xe cua ban bi tu choi. Ly do: {0}", "Hồ sơ chủ xe của bạn bị từ chối. Lý do: {0}", "Owner application rejected", "Your owner application was rejected. Reason: {0}"),
        new("OwnerApplication", "Ho so chu xe can bo sung", "Hồ sơ chủ xe cần bổ sung", "Ho so chu xe cua ban can bo sung thong tin. Ly do: {0}", "Hồ sơ chủ xe của bạn cần bổ sung thông tin. Lý do: {0}", "Owner application needs more information", "Your owner application needs more information. Reason: {0}"),
        new("OwnerVerification", "CCCD da duoc xac thuc", "CCCD đã được xác thực", "CCCD cua ban da duoc nhan vien xac thuc thanh cong.", "CCCD của bạn đã được nhân viên xác thực thành công.", "CCCD verified", "Your CCCD has been successfully verified by our staff."),
        new("OwnerVerification", "CCCD khong dat yeu cau", "CCCD không đạt yêu cầu", "CCCD cua ban chua dat yeu cau xac minh.", "CCCD của bạn chưa đạt yêu cầu xác minh.", "CCCD does not meet requirements", "Your CCCD does not meet the verification requirements."),
        new("OwnerVerification", "CCCD can bo sung", "CCCD cần bổ sung", "Vui long chup lai anh CCCD ro hon de tiep tuc xac minh.", "Vui lòng chụp lại ảnh CCCD rõ hơn để tiếp tục xác minh.", "CCCD needs to be resubmitted", "Please retake a clearer photo of your CCCD to continue verification."),
        new("OwnerVerification", "Cap nhat xac thuc CCCD", "Cập nhật xác thực CCCD", "Trang thai xac thuc CCCD cua ban da duoc cap nhat.", "Trạng thái xác thực CCCD của bạn đã được cập nhật.", "CCCD verification updated", "Your CCCD verification status has been updated."),
        new("DriverLicenseVerification", "GPLX da duoc xac minh", "GPLX đã được xác minh", "Giay phep lai xe cua ban da duoc xac minh thanh cong.", "Giấy phép lái xe của bạn đã được xác minh thành công.", "Driver's license verified", "Your driver's license has been successfully verified."),
        new("DriverLicenseVerification", "GPLX dang cho kiem tra", "GPLX đang chờ kiểm tra", "Anh GPLX cua ban can nhan vien kiem tra them.", "Ảnh GPLX của bạn cần nhân viên kiểm tra thêm.", "Driver's license under review", "Your driver's license photo needs to be reviewed by our staff."),
        new("DriverLicenseVerification", "GPLX can bo sung", "GPLX cần bổ sung", "Vui long chup lai anh GPLX ro hon de tiep tuc xac minh.", "Vui lòng chụp lại ảnh GPLX rõ hơn để tiếp tục xác minh.", "Driver's license needs to be resubmitted", "Please retake a clearer photo of your driver's license to continue verification."),
        new("DriverLicenseVerification", "GPLX bi tu choi", "GPLX bị từ chối", "Giay phep lai xe cua ban chua dat yeu cau xac minh.", "Giấy phép lái xe của bạn chưa đạt yêu cầu xác minh.", "Driver's license rejected", "Your driver's license does not meet the verification requirements."),
        new("DriverLicenseVerification", "Xac minh GPLX that bai", "Xác minh GPLX thất bại", "He thong chua the xac minh GPLX. Vui long thu lai sau.", "Hệ thống chưa thể xác minh GPLX. Vui lòng thử lại sau.", "Driver's license verification failed", "The system could not verify your driver's license. Please try again later."),
        new("DriverLicenseVerification", "Cap nhat xac minh GPLX", "Cập nhật xác minh GPLX", "Trang thai xac minh GPLX cua ban da duoc cap nhat.", "Trạng thái xác minh GPLX của bạn đã được cập nhật.", "Driver's license verification updated", "Your driver's license verification status has been updated."),
        new("ContractReminder", "Hop dong chua duoc ky", "Hợp đồng chưa được ký", "{0} (phien ban {1}): Hop dong tren booking {2} chua duoc ky day du. Vui long ky truoc luc {3}.", "{0} (phiên bản {1}): Hợp đồng trên booking {2} chưa được ký đầy đủ. Vui lòng ký trước lúc {3}.", "Contract not signed", "{0} (version {1}): The contract for booking {2} has not been fully signed. Please sign before {3}."),
        new("Booking", "Khách hàng đã hủy booking", "Khách hàng đã hủy booking", "{0}: Khách đã hủy. Tiền cọc giữ lại: {1}đ.", "{0}: Khách đã hủy. Tiền cọc giữ lại: {1}đ.", "Customer cancelled booking", "{0}: The customer cancelled. Deposit retained: {1} VND."),
        new("Booking", "Đã hủy booking", "Đã hủy booking", "{0}: Số tiền hoàn vào ví là {1}đ.", "{0}: Số tiền hoàn vào ví là {1}đ.", "Booking cancelled", "{0}: {1} VND has been refunded to your wallet."),
        new("Booking", "Đã hủy booking", "Đã hủy booking", "{0}: Booking đã được hủy miễn phí.", "{0}: Booking đã được hủy miễn phí.", "Booking cancelled", "{0}: The booking was cancelled free of charge."),
        new("Booking", "Chủ xe đã hủy booking", "Chủ xe đã hủy booking", "{0}: Chủ xe đã hủy. Toàn bộ tiền cọc {1}đ sẽ được hoàn vào ví của bạn.", "{0}: Chủ xe đã hủy. Toàn bộ tiền cọc {1}đ sẽ được hoàn vào ví của bạn.", "Owner cancelled booking", "{0}: The owner cancelled. Your full deposit of {1} VND will be refunded to your wallet."),
        new("Booking", "Đã hủy booking", "Đã hủy booking", "{0}: Bạn đã hủy booking. Toàn bộ tiền cọc đã hoàn cho khách hàng.", "{0}: Bạn đã hủy booking. Toàn bộ tiền cọc đã hoàn cho khách hàng.", "Booking cancelled", "{0}: You cancelled the booking. The full deposit has been refunded to the customer."),
        new("Booking", "Khách chấp nhận chờ xe", "Khách chấp nhận chờ xe", "{0}: Khách chấp nhận chờ nếu chuyến trước trả muộn. Hệ thống sẽ tự kéo dài giờ thuê của khách bằng số giờ trễ.", "{0}: Khách chấp nhận chờ nếu chuyến trước trả muộn. Hệ thống sẽ tự kéo dài giờ thuê của khách bằng số giờ trễ.", "Customer accepted waiting", "{0}: The customer accepts waiting if the previous trip returns late. The system will automatically extend their rental hours by the delay."),
        new("Booking", "Đã đăng ký chờ xe", "Đã đăng ký chờ xe", "{0}: Bạn sẽ được tự động bù giờ thuê bằng đúng số giờ trễ nếu chuyến trước trả muộn. Nếu tới giờ nhận xe mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.", "{0}: Bạn sẽ được tự động bù giờ thuê bằng đúng số giờ trễ nếu chuyến trước trả muộn. Nếu tới giờ nhận xe mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.", "Waiting registered", "{0}: Your rental hours will be automatically compensated by the exact delay if the previous trip returns late. If the car is still not ready at your pickup time, you can cancel free of charge with a 100% deposit refund."),
        new("Booking", "Đã tự động bù giờ thuê", "Đã tự động bù giờ thuê", "{0}: Chuyến trước trả muộn nên hệ thống đã kéo dài giờ thuê của bạn thêm {1} giờ (giá trị {2}đ lấy từ phí trả muộn của chuyến trước). Giờ trả mới: {3}.", "{0}: Chuyến trước trả muộn nên hệ thống đã kéo dài giờ thuê của bạn thêm {1} giờ (giá trị {2}đ lấy từ phí trả muộn của chuyến trước). Giờ trả mới: {3}.", "Rental hours automatically compensated", "{0}: Because the previous trip returned late, the system has extended your rental by {1} hours (worth {2} VND from the previous trip's late fee). New return time: {3}."),
        new("Booking", "Đã tự động bù giờ thuê cho khách", "Đã tự động bù giờ thuê cho khách", "{0}: Khách chấp nhận chờ do chuyến trước trả muộn; hệ thống đã kéo dài giờ thuê thêm {1} giờ (bù từ phí trả muộn {2}đ của chuyến trước).", "{0}: Khách chấp nhận chờ do chuyến trước trả muộn; hệ thống đã kéo dài giờ thuê thêm {1} giờ (bù từ phí trả muộn {2}đ của chuyến trước).", "Rental hours compensated for customer", "{0}: The customer accepted waiting due to the previous trip's late return; the system extended the rental by {1} hours (compensated from the previous trip's late fee of {2} VND)."),
        new("Booking", "Khách hàng báo đã trả xe", "Khách hàng báo đã trả xe", "{0}: Khách hàng báo đã trả xe. Vui lòng lập biên bản check-out và xác nhận đã nhận xe.", "{0}: Khách hàng báo đã trả xe. Vui lòng lập biên bản check-out và xác nhận đã nhận xe.", "Customer reported returning the car", "{0}: The customer reported returning the car. Please complete the check-out report and confirm receipt of the vehicle."),
        new("Booking", "Còn tiền thuê chưa thanh toán", "Còn tiền thuê chưa thanh toán", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê. Khoản cọc chưa được giải ngân cho chủ xe.", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê. Khoản cọc chưa được giải ngân cho chủ xe.", "Outstanding rental balance", "{0}: You still owe {1} VND in rental fees. The deposit has not been released to the owner."),
        new("Booking", "Còn tiền thuê chưa thanh toán", "Còn tiền thuê chưa thanh toán", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê để hoàn tất chuyến đi.", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê để hoàn tất chuyến đi.", "Outstanding rental balance", "{0}: You still owe {1} VND in rental fees to complete the trip."),
        new("Booking", "Còn tiền thuê chưa thanh toán", "Còn tiền thuê chưa thanh toán", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê. Chuyến đi chỉ được hoàn tất sau khi thanh toán đủ.", "{0}: Bạn còn phải thanh toán {1}đ tiền thuê. Chuyến đi chỉ được hoàn tất sau khi thanh toán đủ.", "Outstanding rental balance", "{0}: You still owe {1} VND in rental fees. The trip can only be completed once fully paid."),
        new("Booking", "Chuyến đi đã hoàn tất", "Chuyến đi đã hoàn tất", "{0}: Hệ thống đã tự động xác nhận bạn đã trả xe. Chuyến đi đã hoàn tất.", "{0}: Hệ thống đã tự động xác nhận bạn đã trả xe. Chuyến đi đã hoàn tất.", "Trip completed", "{0}: The system has automatically confirmed that you returned the car. The trip is complete."),
        new("Booking", "Chuyến đi đã hoàn tất", "Chuyến đi đã hoàn tất", "{0}: Hệ thống đã tự động xác nhận khách đã trả xe. Chuyến đi đã hoàn tất.", "{0}: Hệ thống đã tự động xác nhận khách đã trả xe. Chuyến đi đã hoàn tất.", "Trip completed", "{0}: The system has automatically confirmed that the customer returned the car. The trip is complete."),
        new("Booking", "Hệ thống đã xác nhận trả xe", "Hệ thống đã xác nhận trả xe", "{0}: Hệ thống đã tự xác nhận biên bản trả xe sau {1} giờ không có phản hồi từ bạn. Chủ xe sẽ kiểm tra và xác nhận nhận lại xe.", "{0}: Hệ thống đã tự xác nhận biên bản trả xe sau {1} giờ không có phản hồi từ bạn. Chủ xe sẽ kiểm tra và xác nhận nhận lại xe.", "Return confirmed by the system", "{0}: The system has automatically confirmed the return report after {1} hours without a response from you. The owner will inspect and confirm receipt of the vehicle."),
        new("Booking", "Biên bản trả xe đã được sửa", "Biên bản trả xe đã được sửa", "Vui lòng kiểm tra giờ bàn giao và phụ phí của phiên bản mới trước khi xác nhận.", "Vui lòng kiểm tra giờ bàn giao và phụ phí của phiên bản mới trước khi xác nhận.", "Check-out report amended", "Please review the handover time and surcharges of the new version before confirming."),
        new("Booking", "Khách yêu cầu lập lại biên bản nhận xe", "Khách yêu cầu lập lại biên bản nhận xe", "{0}: {1}", "{0}: {1}", "Customer requested a revised handover report", "{0}: {1}"),
        new("Booking", "Hệ thống đã tự duyệt nhận xe", "Hệ thống đã tự duyệt nhận xe", "{0}: Hệ thống tự duyệt biên bản check-in do hết thời gian chờ xác nhận.", "{0}: Hệ thống tự duyệt biên bản check-in do hết thời gian chờ xác nhận.", "Pickup auto-confirmed by the system", "{0}: The system auto-approved the check-in report because the confirmation window expired."),
        new("Booking", "Khách đã xác nhận nhận xe", "Khách đã xác nhận nhận xe", "{0}: Khách đã xác nhận biên bản check-in và nhận xe.", "{0}: Khách đã xác nhận biên bản check-in và nhận xe.", "Customer confirmed pickup", "{0}: The customer confirmed the check-in report and received the car."),
        new("Booking", "Check-in đã được xác nhận", "Check-in đã được xác nhận", "{0}: Nhân viên đã xác nhận check-in thay khách.", "{0}: Nhân viên đã xác nhận check-in thay khách.", "Check-in confirmed", "{0}: Staff confirmed the check-in on behalf of the customer."),
        new("Booking", "Hệ thống đã tự duyệt trả xe", "Hệ thống đã tự duyệt trả xe", "{0}: Hệ thống tự duyệt biên bản check-out do hết thời gian chờ. Vui lòng kiểm tra và xác nhận đã nhận xe.", "{0}: Hệ thống tự duyệt biên bản check-out do hết thời gian chờ. Vui lòng kiểm tra và xác nhận đã nhận xe.", "Return auto-confirmed by the system", "{0}: The system auto-approved the check-out report because the waiting window expired. Please inspect and confirm receipt of the vehicle."),
        new("Booking", "Khách đã xác nhận trả xe", "Khách đã xác nhận trả xe", "{0}: Khách đã xác nhận biên bản check-out và trả xe. Vui lòng kiểm tra và xác nhận đã nhận xe.", "{0}: Khách đã xác nhận biên bản check-out và trả xe. Vui lòng kiểm tra và xác nhận đã nhận xe.", "Customer confirmed return", "{0}: The customer confirmed the check-out report and returned the car. Please inspect and confirm receipt of the vehicle."),
        new("Booking", "Chủ xe đã xác nhận nhận tiền phụ thu", "Chủ xe đã xác nhận nhận tiền phụ thu", "{0}: Đã ghi nhận tiền phụ thu trực tiếp. Xem trạng thái nhận lại xe trong chi tiết chuyến.", "{0}: Đã ghi nhận tiền phụ thu trực tiếp. Xem trạng thái nhận lại xe trong chi tiết chuyến.", "Owner confirmed receiving the surcharge", "{0}: The direct surcharge payment has been recorded. See the vehicle return status in the trip details."),
        new("Booking", "Khách cập nhật thanh toán phụ thu", "Khách cập nhật thanh toán phụ thu", "{0}: Mở chi tiết chuyến để kiểm tra thanh toán phụ thu.", "{0}: Mở chi tiết chuyến để kiểm tra thanh toán phụ thu.", "Customer updated surcharge payment", "{0}: Open the trip details to review the surcharge payment."),
        new("Booking", "Chủ xe đã xác nhận nhận xe", "Chủ xe đã xác nhận nhận xe", "{0}: Chủ xe đã xác nhận đã nhận xe. Chuyến đi đã hoàn tất.", "{0}: Chủ xe đã xác nhận đã nhận xe. Chuyến đi đã hoàn tất.", "Owner confirmed receiving the car", "{0}: The owner confirmed receiving the car. The trip is complete."),
        new("Booking", "Khách báo chủ xe không giao xe", "Khách báo chủ xe không giao xe", "{0}: Khách hàng báo cáo bạn không giao xe đúng lịch. Booking đã bị hủy, hoàn cọc cho khách và bạn bị trừ điểm uy tín.", "{0}: Khách hàng báo cáo bạn không giao xe đúng lịch. Booking đã bị hủy, hoàn cọc cho khách và bạn bị trừ điểm uy tín.", "Customer reported owner no-show", "{0}: The customer reported that you did not hand over the car on schedule. The booking was cancelled, the deposit was refunded to the customer, and your reputation score was deducted."),
        new("Booking", "Cảnh báo: xe có thể được trả muộn", "Cảnh báo: xe có thể được trả muộn", "{0}: Chuyến trước của xe đang quá hạn trả. Bạn có thể chấp nhận chờ (hệ thống tự bù giờ thuê) hoặc chờ tới giờ nhận xe; nếu tới giờ nhận mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.", "{0}: Chuyến trước của xe đang quá hạn trả. Bạn có thể chấp nhận chờ (hệ thống tự bù giờ thuê) hoặc chờ tới giờ nhận xe; nếu tới giờ nhận mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.", "Warning: the car may be returned late", "{0}: The car's previous trip is overdue. You can accept waiting (the system automatically compensates rental hours) or wait until your pickup time; if the car is still not ready at pickup time, you can cancel free of charge with a 100% deposit refund."),
        new("Booking", "Xe đã quá giờ trả", "Xe đã quá giờ trả", "{0}: Chuyến thuê đã quá giờ trả dự kiến; phí trả muộn có thể được áp dụng. Vui lòng hoàn tất bàn giao xe sớm nhất có thể.", "{0}: Chuyến thuê đã quá giờ trả dự kiến; phí trả muộn có thể được áp dụng. Vui lòng hoàn tất bàn giao xe sớm nhất có thể.", "Car past return time", "{0}: The trip has passed its expected return time; late fees may apply. Please complete the vehicle handover as soon as possible."),
        new("Booking", "Booking đã tự động bị từ chối", "Booking đã tự động bị từ chối", "{0}: {1}", "{0}: {1}", "Booking automatically rejected", "{0}: {1}"),
        new("Booking", "Booking đã tự động bị hủy", "Booking đã tự động bị hủy", "{0}: {1}", "{0}: {1}", "Booking automatically cancelled", "{0}: {1}"),
        new("Booking", "Booking đã tự động bị hủy do chưa ký hợp đồng", "Booking đã tự động bị hủy do chưa ký hợp đồng", "{0}: {1}", "{0}: {1}", "Booking automatically cancelled — contract not signed", "{0}: {1}"),
        new("Booking", "Voucher bù trừ chuyến xe trả muộn", "Voucher bù trừ chuyến xe trả muộn", "{0}: Tặng bạn mã {1} giảm {2}đ cho lần đặt xe tiếp theo (hiệu lực {3} ngày).", "{0}: Tặng bạn mã {1} giảm {2}đ cho lần đặt xe tiếp theo (hiệu lực {3} ngày).", "Late-return compensation voucher", "{0}: Here is code {1} for {2} VND off your next booking (valid for {3} days)."),
        new("BookingReminder", "Sắp đến giờ nhận xe", "Sắp đến giờ nhận xe", "{0}: Lịch nhận xe lúc {1} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao xe đúng lịch.", "{0}: Lịch nhận xe lúc {1} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao xe đúng lịch.", "Pickup time approaching", "{0}: Pickup is scheduled at {1} (Vietnam time). Please coordinate the vehicle inspection and handover on schedule."),
        new("BookingReminder", "Sắp đến giờ trả xe", "Sắp đến giờ trả xe", "{0}: Lịch trả xe lúc {1} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao lại xe đúng lịch.", "{0}: Lịch trả xe lúc {1} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao lại xe đúng lịch.", "Return time approaching", "{0}: Return is scheduled at {1} (Vietnam time). Please coordinate the vehicle inspection and hand the car back on schedule."),
        new("BookingReminder", "Biên bản nhận xe cần nhân viên hỗ trợ", "Biên bản nhận xe cần nhân viên hỗ trợ", "{0}: Biên bản chưa được thống nhất sau nhiều lần điều chỉnh. Vui lòng gửi bằng chứng trong Yêu cầu hỗ trợ; chưa xác nhận nhận xe thay khách.", "{0}: Biên bản chưa được thống nhất sau nhiều lần điều chỉnh. Vui lòng gửi bằng chứng trong Yêu cầu hỗ trợ; chưa xác nhận nhận xe thay khách.", "Handover report needs staff support", "{0}: The report has not been agreed after several revisions. Please submit evidence in a Support request; the customer's pickup has not been confirmed on their behalf."),
        new("BookingReminder", "Cần xác minh việc nhận xe", "Cần xác minh việc nhận xe", "{0}: Biên bản nhận xe chờ xử lý quá 24 giờ. Nhân viên cần liên hệ hai bên; chưa tự kết luận khách không đến nhận xe.", "{0}: Biên bản nhận xe chờ xử lý quá 24 giờ. Nhân viên cần liên hệ hai bên; chưa tự kết luận khách không đến nhận xe.", "Pickup verification required", "{0}: The handover report has been pending for over 24 hours. Staff must contact both parties; do not conclude the customer did not show up."),
        new("Contract", "Đã thu thêm tiền cọc khi gia hạn hợp đồng", "Đã thu thêm tiền cọc khi gia hạn hợp đồng", "{0}: Đã thu thêm {1}đ tiền cọc từ ví khi gia hạn hợp đồng.", "{0}: Đã thu thêm {1}đ tiền cọc từ ví khi gia hạn hợp đồng.", "Additional deposit collected for contract extension", "{0}: An additional {1} VND deposit was collected from your wallet for the contract extension."),
        new("Contract", "Khách đã thanh toán cọc bổ sung khi gia hạn", "Khách đã thanh toán cọc bổ sung khi gia hạn", "{0}: Khách đã bổ sung {1}đ tiền cọc khi gia hạn hợp đồng.", "{0}: Khách đã bổ sung {1}đ tiền cọc khi gia hạn hợp đồng.", "Customer paid additional deposit for extension", "{0}: The customer added {1} VND in deposit for the contract extension."),
        new("Contract", "Cần thanh toán cọc bổ sung để hoàn tất gia hạn", "Cần thanh toán cọc bổ sung để hoàn tất gia hạn", "Bạn yêu cầu gia hạn hợp đồng {0} (v{1}). Ví không đủ tiền, vui lòng thanh toán {2}đ qua PayOS trước {3}. Nếu quá hạn, yêu cầu gia hạn sẽ bị hủy. Thanh toán tại: {4}", "Bạn yêu cầu gia hạn hợp đồng {0} (v{1}). Ví không đủ tiền, vui lòng thanh toán {2}đ qua PayOS trước {3}. Nếu quá hạn, yêu cầu gia hạn sẽ bị hủy. Thanh toán tại: {4}", "Additional deposit required to complete the extension", "You requested an extension of contract {0} (v{1}). Your wallet has insufficient funds; please pay {2} VND via PayOS before {3}. If overdue, the extension request will be cancelled. Pay at: {4}"),
        new("Contract", "Khách cần thanh toán cọc bổ sung khi gia hạn", "Khách cần thanh toán cọc bổ sung khi gia hạn", "Booking {0}: khách cần thanh toán {1}đ trước {2} để hoàn tất gia hạn.", "Booking {0}: khách cần thanh toán {1}đ trước {2} để hoàn tất gia hạn.", "Customer needs to pay additional deposit for extension", "Booking {0}: the customer must pay {1} VND before {2} to complete the extension."),
        new("Contract", "Yêu cầu gia hạn hợp đồng đã bị hủy", "Yêu cầu gia hạn hợp đồng đã bị hủy", "Yêu cầu gia hạn {0} (v{1}) đã bị hủy do chưa thanh toán cọc bổ sung đúng hạn. Hợp đồng {2} (v{3}) tiếp tục hiệu lực.", "Yêu cầu gia hạn {0} (v{1}) đã bị hủy do chưa thanh toán cọc bổ sung đúng hạn. Hợp đồng {2} (v{3}) tiếp tục hiệu lực.", "Contract extension request cancelled", "Extension request {0} (v{1}) was cancelled because the additional deposit was not paid on time. Contract {2} (v{3}) remains in effect."),
        new("Contract", "Hợp đồng chờ ký", "Hợp đồng chờ ký", "Hợp đồng {0} (phiên bản {1}) đã sẵn sàng để ký. Vui lòng mở MoveVN để xem nội dung và yêu cầu OTP tại bước ký.\n{2}", "Hợp đồng {0} (phiên bản {1}) đã sẵn sàng để ký. Vui lòng mở MoveVN để xem nội dung và yêu cầu OTP tại bước ký.\n{2}", "Contract ready to sign", "Contract {0} (version {1}) is ready to sign. Please open MoveVN to review the content and request an OTP at the signing step.\n{2}"),
        new("Contract", "Yêu cầu gia hạn hợp đồng", "Yêu cầu gia hạn hợp đồng", "Khách thuê yêu cầu gia hạn hợp đồng {0} thêm {1} ngày.\nGhi chú: {2}\nMở MoveVN để duyệt hoặc từ chối yêu cầu.", "Khách thuê yêu cầu gia hạn hợp đồng {0} thêm {1} ngày.\nGhi chú: {2}\nMở MoveVN để duyệt hoặc từ chối yêu cầu.", "Contract extension request", "The customer requests to extend contract {0} by {1} days.\nNote: {2}\nOpen MoveVN to approve or reject the request."),
        new("Contract", "Yêu cầu gia hạn hợp đồng", "Yêu cầu gia hạn hợp đồng", "Khách thuê yêu cầu gia hạn hợp đồng {0} thêm {1} ngày.\nMở MoveVN để duyệt hoặc từ chối yêu cầu.", "Khách thuê yêu cầu gia hạn hợp đồng {0} thêm {1} ngày.\nMở MoveVN để duyệt hoặc từ chối yêu cầu.", "Contract extension request", "The customer requests to extend contract {0} by {1} days.\nOpen MoveVN to approve or reject the request."),
        new("Contract", "Yêu cầu gia hạn được duyệt", "Yêu cầu gia hạn được duyệt", "Chủ xe đã duyệt yêu cầu gia hạn {0} ngày. Hợp đồng phiên bản {1} đang chờ hai bên ký lại.", "Chủ xe đã duyệt yêu cầu gia hạn {0} ngày. Hợp đồng phiên bản {1} đang chờ hai bên ký lại.", "Extension request approved", "The owner approved your request to extend by {0} days. Contract version {1} is now waiting for both parties to sign again."),
        new("Contract", "Yêu cầu gia hạn bị từ chối", "Yêu cầu gia hạn bị từ chối", "Chủ xe đã từ chối yêu cầu gia hạn {0} ngày. Lý do: {1}", "Chủ xe đã từ chối yêu cầu gia hạn {0} ngày. Lý do: {1}", "Extension request rejected", "The owner rejected your request to extend by {0} days. Reason: {1}"),
        new("Dispute", "Booking có tranh chấp mới", "Booking có tranh chấp mới", "Booking {0} vừa được mở tranh chấp.", "Booking {0} vừa được mở tranh chấp.", "Booking has a new dispute", "Booking {0} has just been opened as a dispute."),
        new("Dispute", "Đã bổ sung bằng chứng", "Đã bổ sung bằng chứng", "Bên còn lại đã gửi phản hồi bằng chứng. Mở hồ sơ để xem trạng thái mới.", "Bên còn lại đã gửi phản hồi bằng chứng. Mở hồ sơ để xem trạng thái mới.", "Evidence added", "The other party has submitted evidence in response. Open the case to see the new status."),
        new("Dispute", "Tranh chấp cần Admin xử lý", "Tranh chấp cần Admin xử lý", "Nhân viên chuyển hồ sơ.", "Nhân viên chuyển hồ sơ.", "Dispute needs admin handling", "The case was escalated by staff."),
        new("Dispute", "Tranh chấp cần Admin xử lý", "Tranh chấp cần Admin xử lý", "{0}", "{0}", "Dispute needs admin handling", "{0}"),
        new("Dispute", "Tranh chấp mới", "Tranh chấp mới", "Booking {0} vừa có tranh chấp mới.", "Booking {0} vừa có tranh chấp mới.", "New dispute", "Booking {0} has a new dispute."),
        new("Dispute", "Tranh chấp đang được xử lý", "Tranh chấp đang được xử lý", "Nhân viên đã bắt đầu điều tra tranh chấp.", "Nhân viên đã bắt đầu điều tra tranh chấp.", "Dispute under investigation", "Staff have started investigating the dispute."),
        new("Dispute", "Cần bổ sung bằng chứng", "Cần bổ sung bằng chứng", "{0}", "{0}", "More evidence required", "{0}"),
        new("Dispute", "Đã bổ sung bằng chứng", "Đã bổ sung bằng chứng", "Hồ sơ có bằng chứng mới.", "Hồ sơ có bằng chứng mới.", "Evidence added", "The case has new evidence."),
        new("Dispute", "Kết quả xử lý tranh chấp", "Kết quả xử lý tranh chấp", "{0}", "{0}", "Dispute resolution result", "{0}"),
        new("Dispute", "Admin đã xử lý tranh chấp", "Admin đã xử lý tranh chấp", "{0}", "{0}", "Admin resolved the dispute", "{0}"),
        new("Dispute", "Tranh chấp đã chuyển Admin", "Tranh chấp đã chuyển Admin", "Hồ sơ đang chờ Admin xem xét.", "Hồ sơ đang chờ Admin xem xét.", "Dispute escalated to admin", "The case is awaiting admin review."),
        new("Dispute", "Tranh chấp đã chuyển Admin", "Tranh chấp đã chuyển Admin", "{0}", "{0}", "Dispute escalated to admin", "{0}"),
        new("Dispute", "Đã ghi nhận chấp nhận kết quả", "Đã ghi nhận chấp nhận kết quả", "Trạng thái hồ sơ đã được cập nhật.", "Trạng thái hồ sơ đã được cập nhật.", "Acceptance recorded", "The case status has been updated."),
        new("Dispute", "Tranh chấp đã đóng", "Tranh chấp đã đóng", "Hai bên đã chấp nhận kết quả.", "Hai bên đã chấp nhận kết quả.", "Dispute closed", "Both parties accepted the result."),
        new("Dispute", "Tranh chấp đã đóng", "Tranh chấp đã đóng", "Hai bên đã xác nhận quyết toán.", "Hai bên đã xác nhận quyết toán.", "Dispute closed", "Both parties confirmed the settlement."),
        new("Dispute", "Đã ghi nhận quyết toán", "Đã ghi nhận quyết toán", "Đã lưu xác nhận thanh toán trực tiếp giữa hai bên.", "Đã lưu xác nhận thanh toán trực tiếp giữa hai bên.", "Settlement recorded", "The direct payment confirmation between both parties has been saved."),
        new("Dispute", "Tranh chấp đã được đóng", "Tranh chấp đã được đóng", "{0}", "{0}", "Dispute closed", "{0}"),
        new("Dispute", "Tranh chấp quá hạn cần xử lý", "Tranh chấp quá hạn cần xử lý", "Booking {0}: Hồ sơ #{1} quá hạn phản hồi/quyết toán, Admin cần theo dõi. Không tự chấp nhận kết quả hoặc ghi đã thanh toán.", "Booking {0}: Hồ sơ #{1} quá hạn phản hồi/quyết toán, Admin cần theo dõi. Không tự chấp nhận kết quả hoặc ghi đã thanh toán.", "Overdue dispute needs handling", "Booking {0}: Case #{1} is past its response/settlement deadline; admins must follow up. Do not auto-accept the result or mark it paid."),
        new("TrafficFine", "Đã xác minh hồ sơ phạt nguội", "Đã xác minh hồ sơ phạt nguội", "Khách thuê cần phản hồi trách nhiệm. Xác nhận trách nhiệm chưa đồng nghĩa đã thanh toán.", "Khách thuê cần phản hồi trách nhiệm. Xác nhận trách nhiệm chưa đồng nghĩa đã thanh toán.", "Traffic fine case verified", "The customer must respond regarding responsibility. Confirming responsibility does not mean payment has been made."),
        new("TrafficFine", "Khách đã xác nhận trách nhiệm", "Khách đã xác nhận trách nhiệm", "Hồ sơ tiếp tục chờ chứng từ thanh toán.", "Hồ sơ tiếp tục chờ chứng từ thanh toán.", "Customer accepted responsibility", "The case is still awaiting payment documents."),
        new("TrafficFine", "Khách phản đối hồ sơ phạt nguội", "Khách phản đối hồ sơ phạt nguội", "Nhân viên cần xem phản hồi và bằng chứng trước khi xác minh lại.", "Nhân viên cần xem phản hồi và bằng chứng trước khi xác minh lại.", "Customer disputes the traffic fine", "Staff must review the response and evidence before re-verifying."),
        new("TrafficFine", "Có chứng từ xử lý phạt nguội", "Có chứng từ xử lý phạt nguội", "Chứng từ đang chờ nhân viên xác minh; chưa ghi nhận đã thanh toán hoàn tất.", "Chứng từ đang chờ nhân viên xác minh; chưa ghi nhận đã thanh toán hoàn tất.", "Traffic fine payment document received", "The document is awaiting staff verification; payment has not been recorded as complete."),
        new("TrafficFine", "Chủ xe xác nhận đã nhận tiền hoàn trả", "Chủ xe xác nhận đã nhận tiền hoàn trả", "Nhân viên cần đối chiếu chứng từ trước khi đóng hồ sơ.", "Nhân viên cần đối chiếu chứng từ trước khi đóng hồ sơ.", "Owner confirmed receiving the reimbursement", "Staff must cross-check the documents before closing the case."),
        new("TrafficFine", "Đã xác minh hoàn tất phạt nguội", "Đã xác minh hoàn tất phạt nguội", "Đã ghi nhận hoàn tất dựa trên chứng từ được kiểm tra; không có khoản trừ cọc hoặc ví tự động.", "Đã ghi nhận hoàn tất dựa trên chứng từ được kiểm tra; không có khoản trừ cọc hoặc ví tự động.", "Traffic fine verification complete", "Completion recorded based on the reviewed documents; no deposit or wallet deductions were made automatically."),
        new("TrafficFine", "Chứng từ chưa được chấp nhận", "Chứng từ chưa được chấp nhận", "{0}", "{0}", "Document not accepted", "{0}"),
        new("TrafficFine", "Hồ sơ phạt nguội bị từ chối", "Hồ sơ phạt nguội bị từ chối", "Lý do: {0}. Đây là kết quả hồ sơ trên MoveVN, không phải hủy thông báo phạt của cơ quan thông báo.", "Lý do: {0}. Đây là kết quả hồ sơ trên MoveVN, không phải hủy thông báo phạt của cơ quan thông báo.", "Traffic fine case rejected", "Reason: {0}. This is the case result on MoveVN, not a cancellation of the fine issued by the authority."),
        new("GPS", "Yêu cầu bật định vị", "Yêu cầu bật định vị", "{0}: Chủ xe yêu cầu bạn bật GPS để theo dõi vị trí trong chuyến đi.", "{0}: Chủ xe yêu cầu bạn bật GPS để theo dõi vị trí trong chuyến đi.", "Location sharing requested", "{0}: The owner asks you to enable GPS so your location can be tracked during the trip."),
        new("GPS", "GPS đã kết nối lại", "GPS đã kết nối lại", "{0}: Khách thuê đã bật lại chia sẻ vị trí.", "{0}: Khách thuê đã bật lại chia sẻ vị trí.", "GPS reconnected", "{0}: The customer has turned location sharing back on."),
        new("GPS", "Xe mất tín hiệu định vị", "Xe mất tín hiệu định vị", "{0}: Không nhận được vị trí mới từ {1} (giờ Việt Nam). Khách thuê có thể đã tắt GPS hoặc mất kết nối.", "{0}: Không nhận được vị trí mới từ {1} (giờ Việt Nam). Khách thuê có thể đã tắt GPS hoặc mất kết nối.", "Car lost GPS signal", "{0}: No new location received since {1} (Vietnam time). The customer may have turned off GPS or lost connection."),
        new("Payment", "Hoàn tiền cọc bổ sung vào ví", "Hoàn tiền cọc bổ sung vào ví", "Booking {0} không còn giữ cọc; {1}đ đã được hoàn vào ví của bạn.", "Booking {0} không còn giữ cọc; {1}đ đã được hoàn vào ví của bạn.", "Additional deposit refunded to wallet", "Booking {0} no longer holds a deposit; {1} VND has been refunded to your wallet."),
        new("Payment", "Hoàn tiền vào ví", "Hoàn tiền vào ví", "Booking {0}: {1}đ không thể phân bổ vào escrow nên đã được hoàn vào ví của bạn.", "Booking {0}: {1}đ không thể phân bổ vào escrow nên đã được hoàn vào ví của bạn.", "Refund to wallet", "Booking {0}: {1} VND could not be allocated to escrow, so it was refunded to your wallet."),
        new("Payment", "Hoàn tiền cọc vào ví", "Hoàn tiền cọc vào ví", "Booking {0} không còn hiệu lực, {1}đ đã được hoàn vào ví của bạn.", "Booking {0} không còn hiệu lực, {1}đ đã được hoàn vào ví của bạn.", "Deposit refunded to wallet", "Booking {0} is no longer active; {1} VND has been refunded to your wallet."),
        new("Payment", "Khách đã thanh toán phần còn lại", "Khách đã thanh toán phần còn lại", "{0}: khách đã thanh toán {1}đ còn lại bằng ví MoveVN.", "{0}: khách đã thanh toán {1}đ còn lại bằng ví MoveVN.", "Customer paid the balance", "{0}: the customer paid the remaining {1} VND with their MoveVN wallet."),
        new("Payment", "Thanh toán phần còn lại thành công", "Thanh toán phần còn lại thành công", "{0}: bạn đã thanh toán {1}đ còn lại bằng ví MoveVN.", "{0}: bạn đã thanh toán {1}đ còn lại bằng ví MoveVN.", "Balance payment successful", "{0}: you paid the remaining {1} VND with your MoveVN wallet."),
        new("Payment", "Khách đã thanh toán cọc bổ sung", "Khách đã thanh toán cọc bổ sung", "{0}: Khách đã thanh toán {1}đ cọc bổ sung khi gia hạn hợp đồng.", "{0}: Khách đã thanh toán {1}đ cọc bổ sung khi gia hạn hợp đồng.", "Customer paid additional deposit", "{0}: The customer paid {1} VND in additional deposit for the contract extension."),
        new("Payment", "Thanh toán cọc bổ sung thành công", "Thanh toán cọc bổ sung thành công", "{0}: Bạn đã thanh toán {1}đ cọc bổ sung thành công.", "{0}: Bạn đã thanh toán {1}đ cọc bổ sung thành công.", "Additional deposit payment successful", "{0}: You have successfully paid the additional deposit of {1} VND."),
        new("Payment", "Khách đã thanh toán phần còn lại", "Khách đã thanh toán phần còn lại", "{0}: khách đã thanh toán {1}đ còn lại qua PayOS.", "{0}: khách đã thanh toán {1}đ còn lại qua PayOS.", "Customer paid the balance", "{0}: the customer paid the remaining {1} VND via PayOS."),
        new("Payment", "Thanh toán phần còn lại thành công", "Thanh toán phần còn lại thành công", "{0}: bạn đã thanh toán {1}đ còn lại thành công.", "{0}: bạn đã thanh toán {1}đ còn lại thành công.", "Balance payment successful", "{0}: you have successfully paid the remaining {1} VND."),
        new("Payment", "Khách hàng đã thanh toán cọc", "Khách hàng đã thanh toán cọc", "{0}: Khách hàng đã thanh toán cọc thành công qua PayOS.", "{0}: Khách hàng đã thanh toán cọc thành công qua PayOS.", "Customer paid the deposit", "{0}: The customer successfully paid the deposit via PayOS."),
        new("Payment", "Thanh toán cọc thành công", "Thanh toán cọc thành công", "{0}: Bạn đã thanh toán cọc thành công.", "{0}: Bạn đã thanh toán cọc thành công.", "Deposit payment successful", "{0}: You have successfully paid the deposit."),
        new("Payment", "Booking bị hủy do trùng lịch", "Booking bị hủy do trùng lịch", "{0}: Xe đã có người khác đặt cọc trước. Bạn có thể tìm xe khác nhé.", "{0}: Xe đã có người khác đặt cọc trước. Bạn có thể tìm xe khác nhé.", "Booking cancelled due to schedule conflict", "{0}: Someone else has already paid the deposit for this car. Feel free to find another car."),
        new("Payment", "Khách hàng đã thanh toán cọc", "Khách hàng đã thanh toán cọc", "{0}: Khách hàng đã thanh toán cọc thành công bằng ví MoveVN.", "{0}: Khách hàng đã thanh toán cọc thành công bằng ví MoveVN.", "Customer paid the deposit", "{0}: The customer successfully paid the deposit with their MoveVN wallet."),
        new("Payment", "Thanh toán cọc thành công", "Thanh toán cọc thành công", "{0}: Bạn đã thanh toán cọc thành công bằng ví MoveVN.", "{0}: Bạn đã thanh toán cọc thành công bằng ví MoveVN.", "Deposit payment successful", "{0}: You have successfully paid the deposit with your MoveVN wallet."),
        new("SupportTicket", "Support ticket mới", "Support ticket mới", "{0}: {1}", "{0}: {1}", "New support ticket", "{0}: {1}"),
        new("SupportTicket", "Customer đã phản hồi ticket", "Customer đã phản hồi ticket", "{0}: {1}", "{0}: {1}", "Customer replied to ticket", "{0}: {1}"),
        new("SupportTicket", "Staff đã phản hồi ticket", "Staff đã phản hồi ticket", "{0}: {1}", "{0}: {1}", "Staff replied to ticket", "{0}: {1}"),
        new("SupportTicket", "Ticket hỗ trợ đã cập nhật", "Ticket hỗ trợ đã cập nhật", "{0} chuyển sang {1}.", "{0} chuyển sang {1}.", "Support ticket updated", "{0} moved to {1}."),
        new("SupportSla", "Ticket hỗ trợ đã quá hạn", "Ticket hỗ trợ đã quá hạn", "{0} · Đợt {1}: hạn {2} lúc {3} (giờ Việt Nam).", "{0} · Đợt {1}: hạn {2} lúc {3} (giờ Việt Nam).", "Support ticket overdue", "{0} · Cycle {1}: {2} deadline at {3} (Vietnam time)."),
        new("SupportSla", "Ticket hỗ trợ sắp đến hạn", "Ticket hỗ trợ sắp đến hạn", "{0} · Đợt {1}: hạn {2} lúc {3} (giờ Việt Nam).", "{0} · Đợt {1}: hạn {2} lúc {3} (giờ Việt Nam).", "Support ticket due soon", "{0} · Cycle {1}: {2} deadline at {3} (Vietnam time)."),
        new("ReviewReply", "Có phản hồi mới cho đánh giá của bạn", "Có phản hồi mới cho đánh giá của bạn", "{0} đã phản hồi đánh giá của bạn.", "{0} đã phản hồi đánh giá của bạn.", "New reply to your review", "{0} has replied to your review."),
        new("System", "Nạp tiền thành công", "Nạp tiền thành công", "Bạn đã nạp thành công {0}đ vào ví.", "Bạn đã nạp thành công {0}đ vào ví.", "Top-up successful", "You have successfully topped up {0} VND into your wallet."),
        new("System", "Rút tiền thành công", "Rút tiền thành công", "Yêu cầu rút {0}đ đã được xử lý. Tiền đã chuyển vào tài khoản {1} ({2}).", "Yêu cầu rút {0}đ đã được xử lý. Tiền đã chuyển vào tài khoản {1} ({2}).", "Withdrawal successful", "Your withdrawal request for {0} VND has been processed. The money has been transferred to account {1} ({2})."),
        new("System", "Yêu cầu rút tiền bị từ chối", "Yêu cầu rút tiền bị từ chối", "Yêu cầu rút {0}đ đã bị từ chối. Lý do: {1}. Tiền đã được hoàn lại vào ví.", "Yêu cầu rút {0}đ đã bị từ chối. Lý do: {1}. Tiền đã được hoàn lại vào ví.", "Withdrawal request rejected", "Your withdrawal request for {0} VND was rejected. Reason: {1}. The money has been returned to your wallet."),
    ];

    public static (string Title, string Body) Present(string type, string title, string body)
    {
        if (type == "Chat" && title.StartsWith("New message from ", StringComparison.Ordinal))
        {
            var name = title["New message from ".Length..];
            return ("Tin nhắn mới từ " + (name == "MoveVN user" ? "Người dùng MoveVN" : name), body);
        }

        var presentedTitle = title;
        foreach (var template in Templates)
        {
            if (template.Type != type || (title != template.LegacyTitle && title != template.Title))
                continue;

            presentedTitle = template.Title;
            var match = MatchBody(template, body);
            if (match.Success)
            {
                // MatchEvaluator inserts captures literally, including $, braces, line breaks and diacritics.
                return (presentedTitle, Placeholder.Replace(template.Body,
                    token => match.Groups["p" + token.Groups[1].Value].Value));
            }
        }
        return (presentedTitle, body);
    }

    /// <summary>
    /// Same as <see cref="Present(string, string, string)"/> but returns English text for the same
    /// known templates when <paramref name="lang"/> is "en". Any other value (including null)
    /// keeps the exact Vietnamese behavior. When no template body matches, the original
    /// Vietnamese title/body pair is returned as-is instead of mixing languages.
    /// </summary>
    public static (string Title, string Body) Present(string type, string title, string body, string? lang)
    {
        if (lang != "en")
            return Present(type, title, body);

        if (type == "Chat" && title.StartsWith("New message from ", StringComparison.Ordinal))
            return (title, body);

        foreach (var template in Templates)
        {
            if (template.Type != type || (title != template.LegacyTitle && title != template.Title))
                continue;

            var match = MatchBody(template, body);
            if (match.Success)
            {
                return (template.EnTitle, Placeholder.Replace(template.EnBody,
                    token => match.Groups["p" + token.Groups[1].Value].Value));
            }
        }
        return (title, body);
    }

    private static Match MatchBody(Template template, string body)
    {
        var legacy = template.LegacyPattern.Match(body);
        return legacy.Success ? legacy : template.ModernPattern.Match(body);
    }

    private static Regex BuildPattern(string template)
    {
        var pattern = new System.Text.StringBuilder(@"\A");
        var cursor = 0;
        foreach (Match token in Placeholder.Matches(template))
        {
            pattern.Append(Regex.Escape(template[cursor..token.Index]));
            pattern.Append("(?<p").Append(token.Groups[1].Value).Append(@">[\s\S]*?)");
            cursor = token.Index + token.Length;
        }
        pattern.Append(Regex.Escape(template[cursor..])).Append(@"\z");
        try
        {
            return new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        }
        catch (NotSupportedException)
        {
            // NonBacktracking caps automata size (default 1000 nodes); long templates exceed it.
            return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
        }
    }
}
