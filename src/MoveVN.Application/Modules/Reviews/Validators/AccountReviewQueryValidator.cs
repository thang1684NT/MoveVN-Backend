using FluentValidation;
using MoveVN.Application.Modules.Reviews.DTOs;

namespace MoveVN.Application.Modules.Reviews.Validators;

public class AccountReviewQueryValidator : AbstractValidator<AccountReviewQuery>
{
    public AccountReviewQueryValidator()
    {
        RuleFor(query => query.Direction).Must(value => value is "received" or "written")
            .WithMessage("Loại danh sách đánh giá không hợp lệ.");
        RuleFor(query => query.Role).Must(value => value is null or "owner" or "customer")
            .WithMessage("Vai trò đánh giá không hợp lệ.");
        RuleFor(query => query.Rating).InclusiveBetween((byte)1, (byte)5)
            .WithMessage("Điểm đánh giá phải từ 1 đến 5.");
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 20);
    }
}
