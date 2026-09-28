namespace MoveVN.Application.Modules.Contracts.DTOs;

public class CreateContractRequest
{
    public long BookingId { get; set; }
}

public class ConfirmContractOtpRequest
{
    public string Otp { get; set; } = string.Empty;
}

public class VerifyContractPinRequest
{
    public string PinCode { get; set; } = string.Empty;
}

public class ExtendContractRequest
{
    public int AdditionalDays { get; set; }
}

public class CancelContractRequest
{
    public string Reason { get; set; } = string.Empty;
}