using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Reviews.DTOs;

public class AccountReviewPageResponse : PagedResult<AccountReviewResponse>
{
    // Summary covers the selected direction and booking role, before the star filter.
    public int TotalReviews { get; set; }
    public decimal? AverageRating { get; set; }
    public Dictionary<int, int> RatingCounts { get; set; } = [];
}
