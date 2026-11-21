using System.Linq.Expressions;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Notifications;

public static class NotificationCategories
{
    public static readonly string[] Values = ["booking", "payment", "support", "dispute", "availability", "system"];
    private static readonly string[] BookingTypes = ["booking", "bookingreminder", "contract", "contractreminder"];
    private static readonly string[] PaymentTypes = ["payment", "wallet", "withdrawal", "withdrawalrequest", "refund", "bookingdeposit", "bookingdeposittopup", "bookingbalance"];
    private static readonly string[] SupportTypes = ["supportticket", "supportsla", "support", "ticket"];
    private static readonly string[] DisputeTypes = ["dispute", "violationreport", "trafficfine"];
    // Existing withdrawal writers store System without structured metadata. Match only their
    // known headings; do not rewrite history or infer categories from arbitrary broadcast text.
    private static readonly string[] LegacyWithdrawalTitles = ["rút tiền thành công", "yêu cầu rút tiền bị từ chối",
        "rut tien thanh cong", "yeu cau rut tien bi tu choi", "withdrawal completed", "withdrawal rejected"];

    private static readonly Expression<Func<Notification, string>> Category = notification =>
        SupportTypes.Contains(notification.Type.ToLower()) ? "support" :
        notification.Type.ToLower() == "vehicleavailability" ? "availability" :
        DisputeTypes.Contains(notification.Type.ToLower()) ? "dispute" :
        PaymentTypes.Contains(notification.Type.ToLower()) || notification.Type.ToLower() == "system"
            && LegacyWithdrawalTitles.Contains(notification.Title.ToLower()) ? "payment" :
        BookingTypes.Contains(notification.Type.ToLower()) ? "booking" : "system";

    private static readonly Func<Notification, string> Classify = Category.Compile();

    public static string Resolve(Notification notification) => Classify(notification);

    public static Expression<Func<Notification, bool>> Matches(string category)
        => Expression.Lambda<Func<Notification, bool>>(
            Expression.Equal(Category.Body, Expression.Constant(category)), Category.Parameters);
}
