namespace MoveVN.Application.Modules.Reporting.DTOs;

// Created/Used/Unused/FailedAttempts describe codes created in the selected period,
// using their current persisted state. SuccessfulInPeriod uses UsedAt independently.
public sealed record OtpPurposeReport(string Purpose, int Created, int Used, int Unused,
    long FailedAttempts, int SuccessfulInPeriod);
public sealed record OtpVerificationReport(int Created, int Used, int Unused, long FailedAttempts,
    int SuccessfulInPeriod, int UsedWithoutTimestamp, List<OtpPurposeReport> Purposes);
public sealed record NationalIdStatusReport(string Status, int Count, decimal Percentage);
// Statuses describe requests created in the period. VerifiedInPeriod uses the last
// persisted decision date (ReviewedAt first, otherwise ProcessedAt), across all requests.
public sealed record NationalIdVerificationReport(int Submitted, int Applicants, int VerifiedInPeriod,
    int VerifiedWithoutTimestamp, List<NationalIdStatusReport> Statuses);
public sealed record VerificationExplorerReport(DateTime SnapshotAt, OtpVerificationReport Otp,
    NationalIdVerificationReport NationalId);
