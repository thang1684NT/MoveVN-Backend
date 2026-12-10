namespace MoveVN.Application.Modules.DriverLicenses.Interfaces;

public sealed record DriverLicenseExpiryBackfillResult(
    int Scanned,
    int Updated,
    int Skipped,
    int Failed,
    int WouldUpdate = 0);

/// <summary>
/// Backfill ngày hết hạn GPLX từ dữ liệu OCR đã lưu (không upload lại ảnh,
/// không gọi OCR). Idempotent: chỉ xử lý hồ sơ đang thiếu ngày hết hạn.
/// </summary>
public interface IDriverLicenseExpiryBackfillService
{
    Task<DriverLicenseExpiryBackfillResult> RunAsync(
        int batchSize,
        bool dryRun,
        CancellationToken cancellationToken = default);
}
