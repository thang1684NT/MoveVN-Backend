namespace MoveVN.Domain.Enums;

// Sponsor vocabulary. Mirrors Promotion.WhoBears values ("Owner"/"System"/"Shared")
// so obligation records stay consistent with voucher policy strings.
public static class SponsorType
{
    public const string Owner = "Owner";
    public const string System = "System";
    public const string Shared = "Shared";
}
