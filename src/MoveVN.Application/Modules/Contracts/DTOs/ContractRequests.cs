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

public class CreateExtensionRequestRequest
{
    public long BookingId { get; set; }
    public int AdditionalDays { get; set; }
    public string? Note { get; set; }
}

public class RejectExtensionRequestRequest
{
    public string Reason { get; set; } = string.Empty;
}

public class CancelContractRequest
{
    public string Reason { get; set; } = string.Empty;
}