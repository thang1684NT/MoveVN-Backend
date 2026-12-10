using System.Text.Json;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Encryption;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;

namespace MoveVN.Application.Modules.DriverLicenses.Services;

/// <summary>
/// Backfill ngày hết hạn từ JSON OCR đã lưu trong VerificationRequest.ExternalResultJson.
/// Ưu tiên expiryDate đã trích sẵn, sau đó mới đọc lại rawText bằng parser mới.
/// Không upload lại ảnh, không gọi OCR.space.
/// </summary>
public class DriverLicenseExpiryBackfillService : IDriverLicenseExpiryBackfillService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly HashSet<string> IndefiniteLicenseClasses =
        new(StringComparer.OrdinalIgnoreCase) { "A1", "A", "B1", "A1_CŨ" };

    private readonly ICustomerDriverLicenseRepository _licenses;
    private readonly IDriverLicenseVerificationRepository _verifications;
    private readonly IEncryptionService _encryption;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<DriverLicenseExpiryBackfillService> _logger;

    public DriverLicenseExpiryBackfillService(
        ICustomerDriverLicenseRepository licenses,
        IDriverLicenseVerificationRepository verifications,
        IEncryptionService encryption,
        IUnitOfWork unitOfWork,
        ILogger<DriverLicenseExpiryBackfillService> logger)
    {
        _licenses = licenses;
        _verifications = verifications;
        _encryption = encryption;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<DriverLicenseExpiryBackfillResult> RunAsync(
        int batchSize,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        var rows = await _licenses.GetWithMissingExpiryDateAsync(batchSize, cancellationToken);
        var scanned = 0;
        var updated = 0;
        var wouldUpdate = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var row in rows)
        {
            scanned++;
            try
            {
                var request = await _verifications.GetByIdAsync(row.VerificationRequestId, cancellationToken);
                if (request is null)
                {
                    skipped++;
                    continue;
                }

                var result = Parse(_encryption.Decrypt(request.ExternalResultJson));
                var (date, status) = Resolve(result);
                if (date is null && string.IsNullOrWhiteSpace(status))
                {
                    skipped++;
                    continue;
                }

                if (!dryRun)
                {
                    if (date.HasValue)
                    {
                        row.LicenseExpiryDate = date;
                        row.LicenseExpiryStatus = "FixedDate";
                    }
                    else
                    {
                        row.LicenseExpiryDate = null;
                        row.LicenseExpiryStatus = status;
                    }

                    row.UpdatedAt = DateTime.UtcNow;
                    _licenses.Update(row);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                    updated++;
                }
                else
                {
                    wouldUpdate++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "Driver license expiry backfill failed for license {LicenseId}.", row.Id);
            }
        }

        return new DriverLicenseExpiryBackfillResult(scanned, updated, skipped, failed, wouldUpdate);
    }

    private static DriverLicenseVerificationResult Parse(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new DriverLicenseVerificationResult();
        }

        return JsonSerializer.Deserialize<DriverLicenseVerificationResult>(rawJson, JsonOptions)
            ?? new DriverLicenseVerificationResult();
    }

    private static (DateOnly? Date, string? Status) Resolve(DriverLicenseVerificationResult result)
    {
        var date = DocumentDateParser.Parse(result.Extracted.ExpiryDate);
        if (date.HasValue)
        {
            return (date, "FixedDate");
        }

        var rawStatus = result.Extracted.ExpiryStatus?.Trim();

        if (result.Extracted.RawText.Count > 0)
        {
            var (rawDate, rawExtractStatus) = DriverLicenseExpiryExtractor.Extract(result.Extracted.RawText);
            if (rawDate.HasValue)
            {
                return (rawDate, "FixedDate");
            }

            if (string.Equals(rawExtractStatus, "Unlimited", StringComparison.OrdinalIgnoreCase))
            {
                return (null, "Unlimited");
            }
        }

        if (string.Equals(rawStatus, "Unlimited", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Unlimited");
        }

        if (DriverLicenseClassCodes.Extract(result.Extracted.LicenseClass)
            .Any(code => IndefiniteLicenseClasses.Contains(code)))
        {
            return (null, "Unlimited");
        }

        if (string.Equals(rawStatus, "FixedDate", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null);
        }

        return (null, string.IsNullOrWhiteSpace(rawStatus) ? null : rawStatus);
    }
}
