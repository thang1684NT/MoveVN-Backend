namespace MoveVN.Domain.Entities;

public class CustomerProfile
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Address { get; set; }
    public string? NationalId { get; set; }
    public string? NationalIdHash { get; set; }
    public string? NationalIdMasked { get; set; }
    public string? VerifiedFullName { get; set; }
    public bool NationalIdVerified { get; set; }
    public bool DriverLicenseVerified { get; set; }
    public string? PreferredVehicleType { get; set; }
    public string? BankAccountNumber { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountHolderName { get; set; }
    public string? BankBin { get; set; }
}

