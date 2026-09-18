using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoveVN.Application.Modules.Ai.DTOs;

public class SmartVehicleSearchRequest
{
    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;

    [JsonPropertyName("pickup_city")]
    public string? PickupCity { get; set; }

    [JsonPropertyName("province")]
    public string? Province { get; set; }

    [JsonPropertyName("district")]
    public string? District { get; set; }

    [JsonPropertyName("from_date")]
    public DateTime? FromDate { get; set; }

    [JsonPropertyName("to_date")]
    public DateTime? ToDate { get; set; }

    [JsonPropertyName("customer_lat")]
    public double? CustomerLat { get; set; }

    [JsonPropertyName("customer_lng")]
    public double? CustomerLng { get; set; }

    [JsonPropertyName("radius_km")]
    public double? RadiusKm { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 10;
}

public class AiVehicleSearchRequest
{
    [JsonPropertyName("user_id")]
    public long? UserId { get; set; }

    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;

    [JsonPropertyName("filters")]
    public AiVehicleSearchFilters Filters { get; set; } = new();

    [JsonPropertyName("parsed")]
    public AiParsedVehicleQuery? Parsed { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 10;
}

public class AiVehicleSearchFilters
{
    [JsonPropertyName("pickup_city")]
    public string? PickupCity { get; set; }

    [JsonPropertyName("province")]
    public string? Province { get; set; }

    [JsonPropertyName("district")]
    public string? District { get; set; }

    [JsonPropertyName("from_date")]
    public DateTime? FromDate { get; set; }

    [JsonPropertyName("to_date")]
    public DateTime? ToDate { get; set; }

    [JsonPropertyName("customer_lat")]
    public double? CustomerLat { get; set; }

    [JsonPropertyName("customer_lng")]
    public double? CustomerLng { get; set; }

    [JsonPropertyName("radius_km")]
    public double? RadiusKm { get; set; }
}

public class AiParsedVehicleQuery
{
    [JsonPropertyName("filters")]
    public Dictionary<string, JsonElement> Filters { get; set; } = [];

    [JsonPropertyName("semantic_query")]
    public string SemanticQuery { get; set; } = string.Empty;
}

public class AiVehicleSearchItem
{
    [JsonPropertyName("vehicle_id")]
    public long VehicleId { get; set; }

    [JsonPropertyName("rank")]
    public int Rank { get; set; }

    [JsonPropertyName("match_score")]
    public double MatchScore { get; set; }

    [JsonPropertyName("vector_score")]
    public double? VectorScore { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("vehicle")]
    public JsonElement? Vehicle { get; set; }
}

public class AiVehicleSearchResponse
{
    [JsonPropertyName("parsed")]
    public AiParsedVehicleQuery Parsed { get; set; } = new();

    [JsonPropertyName("items")]
    public List<AiVehicleSearchItem> Items { get; set; } = [];

    [JsonPropertyName("provider_trace")]
    public Dictionary<string, string?> ProviderTrace { get; set; } = [];
}

public class AiModelTestRequest
{
    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("prompt")]
    public string? Prompt { get; set; }
}

public class AiModelTestResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("latency_ms")]
    public long LatencyMs { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class AiHealthResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("service")]
    public string Service { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;
}

public class AiVehicleReindexResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("vehicle_id")]
    public long VehicleId { get; set; }

    [JsonPropertyName("embedding_model")]
    public string EmbeddingModel { get; set; } = string.Empty;

    [JsonPropertyName("content_hash")]
    public string? ContentHash { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class AiVehicleBatchReindexRequest
{
    [JsonPropertyName("vehicle_ids")]
    public List<long> VehicleIds { get; set; } = [];

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 100;

    [JsonPropertyName("include_all_statuses")]
    public bool IncludeAllStatuses { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; } = "Approved";
}

public class AiVehicleBatchReindexResponse
{
    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("indexed")]
    public int Indexed { get; set; }

    [JsonPropertyName("failed")]
    public int Failed { get; set; }

    [JsonPropertyName("items")]
    public List<AiVehicleReindexResponse> Items { get; set; } = [];
}
