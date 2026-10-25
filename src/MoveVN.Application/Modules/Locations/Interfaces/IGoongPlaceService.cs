using MoveVN.Application.Modules.Locations.DTOs;

namespace MoveVN.Application.Modules.Locations.Interfaces;

public interface IGoongPlaceService
{
    Task<GoongPlaceAutocompleteResponse> AutocompleteAsync(string input, int limit = 5, CancellationToken cancellationToken = default);
    Task<GoongPlaceDetailResponse> GetDetailAsync(string placeId, CancellationToken cancellationToken = default);

    /// <summary>Tọa độ → địa chỉ chi tiết (reverse geocoding) cho tính năng theo dõi GPS.</summary>
    Task<string?> ReverseGeocodeAsync(double latitude, double longitude, CancellationToken cancellationToken = default);
}
