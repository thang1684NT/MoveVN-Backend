namespace MoveVN.Application.Modules.Users.DTOs;

/// <summary>
/// Public (unauthenticated) view of a user profile. Only fields that are safe to
/// expose publicly are included — never email, phone or identity data.
/// </summary>
public class PublicUserProfileResponse
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public bool IsOnline { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }

    /// <summary>
    /// True only when the account is an owner whose profile has been approved
    /// (OwnerProfile.IsVerified) and is not suspended/deleted. Mere existence of
    /// an OwnerProfile does not imply an approved owner.
    /// </summary>
    public bool IsOwner { get; set; }

    /// <summary>Owner verification state. Only meaningful when <see cref="IsOwner"/> is true.</summary>
    public bool IsVerified { get; set; }

    /// <summary>Average rating across all public reviews received (1 decimal). Null when none.</summary>
    public decimal? AverageRating { get; set; }

    /// <summary>Reviews received when acting as a vehicle owner (customers reviewing the owner).</summary>
    public int OwnerReviewCount { get; set; }
    public decimal? OwnerAverageRating { get; set; }

    /// <summary>Reviews received when acting as a renter (owners reviewing the customer).</summary>
    public int CustomerReviewCount { get; set; }
    public decimal? CustomerAverageRating { get; set; }

    /// <summary>Bookings completed by this user as the vehicle owner.</summary>
    public int CompletedTripsAsOwner { get; set; }

    /// <summary>Bookings completed by this user as the renter.</summary>
    public int CompletedTripsAsCustomer { get; set; }

    /// <summary>Total public reviews this user received (not limited by the list below).</summary>
    public int TotalReviewsReceived { get; set; }

    /// <summary>Approved, publicly listed vehicles. Empty for non-public owners.</summary>
    public int TotalVehicles { get; set; }

    public List<PublicProfileVehicle> Vehicles { get; set; } = [];
    public List<PublicProfileReview> Reviews { get; set; } = [];
}

public class PublicProfileVehicle
{
    public long Id { get; set; }
    public string BrandName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string? VariantName { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public short Year { get; set; }
    public decimal PricePerDay { get; set; }
    public string? PrimaryImage { get; set; }
    public string Address { get; set; } = string.Empty;
}

public class PublicProfileReview
{
    public long Id { get; set; }
    public long ReviewerId { get; set; }
    public string ReviewerName { get; set; } = string.Empty;
    public string? ReviewerAvatar { get; set; }
    public byte Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>"Owner" for customer-to-owner reviews; "Customer" for owner-to-customer reviews.</summary>
    public string RevieweeRole { get; set; } = "Customer";
    /// <summary>Only returned when the related vehicle listing is still publicly approved.</summary>
    public long? VehicleId { get; set; }
    public string? VehicleName { get; set; }
    public PublicProfileReviewReply? Reply { get; set; }
}

public class PublicProfileReviewReply
{
    public long Id { get; set; }
    public long ReviewId { get; set; }
    public long ReplierId { get; set; }
    public string ReplierName { get; set; } = string.Empty;
    public string? ReplierAvatar { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int Version { get; set; }
}

public class PublicProfileReviewsPageResponse
{
    public List<PublicProfileReview> Reviews { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public Dictionary<int, int> RatingCounts { get; set; } = [];
}
