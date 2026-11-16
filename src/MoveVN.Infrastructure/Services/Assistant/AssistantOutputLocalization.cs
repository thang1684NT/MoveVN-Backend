using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Only trusted product copy is translated here; policy excerpts and business facts stay verbatim.</summary>
public static class AssistantOutputLocalization
{
    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["Tìm xe thuê"] = "Find a rental car", ["Xem đơn của tôi"] = "View my bookings", ["Gặp nhân viên"] = "Talk to staff",
        ["Cuối tuần này"] = "This weekend", ["Ngày mai trong hai ngày"] = "Tomorrow for two days",
        ["Xem xe rẻ nhất"] = "Show the cheapest car", ["Tìm xe khác"] = "Find another car",
        ["Tôi tự đến nhận xe"] = "I will pick up the car", ["Tôi muốn giao xe"] = "I want delivery",
        ["Đặt xe đầu tiên"] = "Book the first car", ["Xem xe rẻ hơn"] = "Show cheaper cars", ["So sánh các xe"] = "Compare these cars",
        ["Rất vui được hỗ trợ bạn! Bạn cần tìm xe hay hỗ trợ thêm về chuyến thuê nào nhé?"] = "You're welcome! Would you like to find a car or get help with a rental?",
        ["Chào bạn! Mình có thể giúp tìm xe, xem đơn thuê hoặc giải đáp chính sách MoveVN. Bạn cần hỗ trợ gì nhé?"] = "Hello! I can help you find a car, check your bookings, or understand MoveVN policies. How can I help?",
        ["Mình hỗ trợ tìm xe, đơn thuê, thanh toán và chính sách MoveVN. Bạn muốn mình giúp việc nào trong các mục này nhé?"] = "I can help with rental cars, bookings, payments, and MoveVN policies. Which would you like help with?",
        ["Mình tìm thấy các chính sách chưa thống nhất nên chưa thể xác nhận. Bạn có muốn gặp nhân viên để kiểm tra giúp không?"] = "The policy sources do not agree, so I cannot confirm this yet. Would you like a staff member to check?",
        ["Mình chưa có đủ thông tin đã xác thực để trả lời chắc chắn. Bạn cho mình biết thêm xe hoặc đơn thuê cần hỗ trợ nhé?"] = "I do not have enough verified information yet. Which car or booking would you like help with?",
        ["Mình tìm được xe để bạn tham khảo bên dưới. Bạn bấm Đặt xe nhanh trên thẻ xe muốn thuê nhé."] = "Here are cars matching your search. Choose Quick booking on a car card to check the rental details before confirming.",
        ["Mình đã ghi nhận xe bạn chọn. Bạn bấm Đặt xe nhanh bên dưới để kiểm tra thời gian thuê và báo giá trước khi xác nhận nhé."] = "I have noted your selected car. Use Quick booking below to check your rental dates and quote before confirming.",
        ["Mình đã ghi nhận xe bạn chọn cùng ngày nhận và trả. Bạn muốn nhận xe và trả xe lúc mấy giờ? Bạn cũng có thể bấm Đặt xe nhanh bên dưới; hai ngày đã được điền sẵn. Mình sẽ kiểm tra lịch trống và báo giá theo thời gian bạn chọn."] = "I have noted your car and rental dates. What pickup and return times would you prefer? You can also use Quick booking below with these dates filled in. Availability and pricing will be checked for your chosen times.",
        ["Mình chưa tìm thấy xe khớp đồng thời lịch thuê và các bộ lọc đã chọn (gồm ngân sách nếu có). Kết quả này không có nghĩa tất cả xe đều bận. Bạn muốn kiểm tra riêng chiếc xe vừa xem hay điều chỉnh ngân sách?"] = "No cars matched all your dates and filters, including the budget if specified. This does not mean every car is unavailable. Would you like to check a specific car or adjust your budget?",
        ["Mình chưa tìm thấy xe khớp bộ lọc này trong danh sách hiện tại; lịch trống chưa được kiểm tra. Bạn muốn mở rộng số chỗ hoặc khu vực tìm xe không?"] = "No cars matched these filters in the current catalog; availability has not been checked. Would you like to change the seat requirement or search area?",
        ["Yêu cầu đã chuyển tới nhân viên. Bạn có thể tiếp tục nhắn tại đây."] = "Your request has been sent to a staff member. You can continue messaging here.",
        ["Mình chưa tra cứu xong. Bạn xem thông tin đã xác thực bên dưới hoặc nhờ nhân viên hỗ trợ nhé."] = "I could not finish the lookup. Please check the verified information below or ask a staff member for help.",
        ["Phần tra cứu đang bị gián đoạn nên mình chưa thể kết luận kết quả. Bạn muốn thử lại hay gặp nhân viên hỗ trợ?"] = "The lookup is temporarily unavailable, so I cannot confirm the result. Would you like to retry or talk to staff?",
        ["Mình chưa tìm thấy kết quả khớp các điều kiện này. Bạn muốn điều chỉnh yêu cầu hay gặp nhân viên hỗ trợ?"] = "I found no results matching these requirements. Would you like to adjust the search or talk to staff?",
        ["Bạn xem thông tin đã xác thực ở thẻ bên dưới nhé. Nếu chưa đủ thông tin, mình có thể hỗ trợ tra cứu tiếp."] = "Please check the verified information in the cards below. I can help look up anything else you need.",
        ["Mình đã tìm được nguồn chính sách liên quan, nhưng chưa xác minh đủ phần diễn giải. Bạn xem nguồn bên dưới hoặc nhờ nhân viên giải thích giúp nhé."] = "I found relevant policy sources, but could not fully verify the explanation. Please check the sources below or ask a staff member to explain.",
        ["Mình chưa có nguồn chính sách đã xác minh cho nội dung này. Bạn có thể xem thông tin xe bên dưới hoặc nhờ nhân viên kiểm tra giúp nhé."] = "I do not have a verified policy source for this yet. Please check the car details below or ask staff to help.",
        ["Mình đang bị gián đoạn khi tra cứu nên chưa thể kết luận kết quả. Bạn thử lại sau một chút hoặc nhờ nhân viên hỗ trợ nhé; yêu cầu của bạn vẫn còn trong cuộc trò chuyện."] = "The lookup is temporarily unavailable, so I cannot confirm the result. Please retry shortly or ask staff for help; your request is still in this conversation.",
        ["Phần tìm xe đang bị gián đoạn nên mình chưa thể kết luận xe còn hay hết. Bạn có thể xem nguồn thông tin đã tra được bên dưới hoặc nhờ nhân viên hỗ trợ nhé."] = "Car search is temporarily unavailable, so I cannot confirm whether cars are available. Please check the verified information below or ask staff for help.",
        ["Hệ thống chưa xác nhận thanh toán thành công. Bạn có thể kiểm tra trạng thái trong đơn thuê."] = "The system has not confirmed successful payment. Please check the payment status in your booking.",
        ["Mình đã chuẩn bị thông tin để bạn kiểm tra. Yêu cầu đặt xe chỉ được gửi sau khi bạn bấm xác nhận."] = "I have prepared the details for your review. The booking request will be submitted only after you confirm.",
        ["Mình chưa xác nhận đơn đã hủy. Bạn cần kiểm tra đề nghị hủy và bấm xác nhận trước khi hệ thống thực hiện."] = "I have not confirmed that the booking is cancelled. Please review the cancellation proposal and confirm before the system processes it.",
        ["Mình chưa có thông số đã xác thực cho phần bạn hỏi trong dữ liệu xe hiện tại. Bạn có thể xem thông tin bên dưới hoặc nhờ nhân viên kiểm tra giúp nhé."] = "The current car data does not contain verified specifications for that question. Please check the details below or ask staff to check.",
        ["Điều kiện CCCD, giấy phép lái xe và hạng bằng cần được đối chiếu với xe cùng chính sách hiện hành. Bạn muốn kiểm tra chiếc xe nào để mình hỗ trợ chính xác?"] = "Identity and driving licence requirements must be checked against the selected car and current policy. Which car would you like to check?",
        ["Mình đã tra được một phần thông tin đã xác thực bên dưới. Phần còn lại đang bị gián đoạn nên mình chưa thể kết luận; bạn có thể thử lại hoặc nhờ nhân viên hỗ trợ."] = "Some verified information is available below. The remaining lookup is unavailable, so I cannot draw a conclusion. Please retry or ask staff for help.",
        ["Bạn xem các xe bên dưới nhé. Khi chọn xe và đủ ngày thuê, mình sẽ kiểm tra lịch trống cho bạn."] = "Please check the cars below. Once you choose a car and rental dates, I can check availability.",
        ["Mình chưa tìm thấy xe phù hợp với các điều kiện này. Bạn muốn mở rộng khu vực hay ngân sách?"] = "I found no cars matching these requirements. Would you like to broaden the area or budget?",
        ["Mình tìm được các nguồn chính sách bên dưới. Bạn muốn làm rõ mục nào?"] = "Here are relevant policy sources. Which part would you like explained?",
        ["Thông tin đơn thuê của bạn ở bên dưới nhé. Bạn muốn kiểm tra thêm phần nào?"] = "Your booking details are below. What else would you like to check?",
        ["Mình đang bị gián đoạn khi tra cứu. Bạn thử lại sau một chút nhé; yêu cầu của bạn vẫn còn trong cuộc trò chuyện."] = "The lookup is temporarily unavailable. Please retry shortly; your request is still in this conversation.",
        ["Tool không được phép."] = "This action is not permitted.",
        ["Không tìm thấy xe."] = "The car was not found.",
        ["Cần khách xác nhận giờ nhận/trả xe; giờ mặc định tìm kiếm không phải giờ đặt xe."] = "Please confirm the pickup and return times; search defaults do not confirm booking times.",
        ["Cần khách đồng ý chuyển nhân viên. Hãy đề nghị chuyển và chờ khách xác nhận."] = "Ask the customer for consent before transferring to staff.",
        ["Chưa tra được hoặc tham số sai. Kiểm tra lại tham số; không suy đoán dữ liệu."] = "The lookup failed or its inputs are invalid. Check the inputs and do not guess facts.",
        ["Cần cả ngày nhận và ngày trả."] = "Both pickup and return dates are required.",
        ["Giá tối thiểu vượt giá tối đa."] = "The minimum price exceeds the maximum price.",
        ["Không có xe thỏa điều kiện cứng. Hỏi khách đổi ngày/khu vực; không tự đổi."] = "No cars match the required constraints. Ask the customer before changing dates or area.",
        ["Phải nói rõ các điều kiện đã nới."] = "Explain which search requirements were broadened.",
        ["Hỏi khách chọn tỉnh/quận cụ thể; chưa có tọa độ được xác thực."] = "Ask the customer to select a province or district; no verified coordinates are available."
        ,["Lịch trống chưa được xác minh cho xe này. Bạn cho mình biết ngày và giờ nhận/trả để kiểm tra chính xác nhé?"] = "Availability has not been verified for this car. What pickup and return dates and times would you like me to check?"
        ,["Mình chưa xác minh được mức giá này từ dữ liệu hiện tại. Bạn xem giá trên thẻ xe hoặc để mình kiểm tra báo giá theo ngày thuê nhé."] = "I could not verify that price from the current data. Please check the car card or let me check a quote for your rental dates."
        ,["Mình đã ghi nhận thời gian để bạn xem lại. Đây là thay đổi tìm kiếm hoặc đề nghị; mình chưa xác nhận đơn thuê đã được cập nhật."] = "I have noted the dates for your review. This updates the search or proposal; I have not confirmed a change to your existing booking."
    };
    public static string Text(string text, string? locale = null) => (locale ?? AssistantLanguage.Current) == "en" && English.TryGetValue(text, out var translated) ? translated : text;
    public static AssistantAnswer Apply(AssistantAnswer answer, string locale) => answer with {
        ReplyLocale = locale, Content = Text(answer.Content, locale), QuickReplies = answer.QuickReplies.Select(reply => Text(reply, locale)).ToList() };
}
