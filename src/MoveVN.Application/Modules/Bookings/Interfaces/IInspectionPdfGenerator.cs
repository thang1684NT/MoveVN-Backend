using MoveVN.Application.Modules.Bookings.DTOs;
namespace MoveVN.Application.Modules.Bookings.Interfaces;

public interface IInspectionPdfGenerator
{
    byte[] Generate(BookingResponse booking, InspectionReportResponse report, IReadOnlyDictionary<long, byte[]>? images = null);
}

public interface IInspectionPdfImageLoader
{
    Task<IReadOnlyDictionary<long, byte[]>> LoadAsync(InspectionReportResponse report, CancellationToken ct = default);
}
