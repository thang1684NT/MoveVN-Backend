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
    [JsonPropertyName("runtime_config")]
    public AiRuntimeTaskConfigResponse? RuntimeConfig { get; set; }
    [JsonPropertyName("simulate_primary_failure")]
    public bool SimulatePrimaryFailure { get; set; }
    [JsonPropertyName("output_schema")]
    public string? OutputSchema { get; set; }
    [JsonPropertyName("timeout_seconds")]
    public int TimeoutSeconds { get; set; } = 30;

    [JsonPropertyName("system_prompt")]
    public string? SystemPrompt { get; set; }

    [JsonPropertyName("user_prompt_template")]
    public string? UserPromptTemplate { get; set; }

    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("prompt")]
    public string? Prompt { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("top_p")]
    public double? TopP { get; set; }

    [JsonPropertyName("top_k")]
    public int? TopK { get; set; }

    [JsonPropertyName("max_tokens")]
    public int? MaxTokens { get; set; }

    [JsonPropertyName("stop_sequences")]
    public string? StopSequences { get; set; }

    [JsonPropertyName("api_key")]
    public string? ApiKey { get; set; }

    [JsonPropertyName("base_url")]
    public string? BaseUrl { get; set; }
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

public class AiProviderDto
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public bool IsEnabled { get; set; }
}

public class UpsertAiProviderRequest
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public class AiProviderKeyDto
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool HasKey { get; set; }
    public bool IsActive { get; set; }
    public int Priority { get; set; }
    public int? DailyLimit { get; set; }
    public int? MonthlyLimit { get; set; }
    public string? LastTestStatus { get; set; }
    public string? LastTestMessage { get; set; }
    public DateTime? LastTestedAt { get; set; }
}

public class UpsertAiProviderKeyRequest
{
    public long ProviderId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ApiKey { get; set; }
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; } = 100;
    public int? DailyLimit { get; set; }
    public int? MonthlyLimit { get; set; }
}

public class AiModelDto
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string ModelCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ModelType { get; set; } = string.Empty;
    public int? ContextWindow { get; set; }
    public int? MaxOutputTokens { get; set; }
    public bool SupportsJson { get; set; }
    public bool SupportsStreaming { get; set; }
    public bool SupportsTools { get; set; }
    public bool IsEnabled { get; set; }
}

public class UpsertAiModelRequest
{
    public long ProviderId { get; set; }
    public string ModelCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ModelType { get; set; } = "chat";
    public int? ContextWindow { get; set; }
    public int? MaxOutputTokens { get; set; }
    public bool SupportsJson { get; set; }
    public bool SupportsStreaming { get; set; }
    public bool SupportsTools { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public class AiTaskDto
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TaskType { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
}

public class UpsertAiTaskRequest
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TaskType { get; set; } = "chat";
    public bool IsEnabled { get; set; } = true;
}

public class AiPromptTemplateDto
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; }
    public string? SystemPrompt { get; set; }
    public string? UserPromptTemplate { get; set; }
    public string? OutputSchema { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertAiPromptTemplateRequest
{
    public long TaskId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
    public string? SystemPrompt { get; set; }
    public string? UserPromptTemplate { get; set; }
    public string? OutputSchema { get; set; }
    public bool IsActive { get; set; } = true;
}

public class AiTaskConfigDto
{
    public string? StepModel { get; set; }
    public long Id { get; set; }
    public long TaskId { get; set; }
    public long ProviderId { get; set; }
    public long ModelId { get; set; }
    public long? ProviderKeyId { get; set; }
    public long? PromptTemplateId { get; set; }
    public decimal Temperature { get; set; }
    public decimal TopP { get; set; }
    public int? TopK { get; set; }
    public int? MaxTokens { get; set; }
    public string? StopSequences { get; set; }
    public string ResponseFormat { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int Priority { get; set; }
    public int FallbackOrder { get; set; }
    public int TimeoutSeconds { get; set; }
}

public class UpsertAiTaskConfigRequest
{
    public string? StepModel { get; set; }
    public long TaskId { get; set; }
    public long ProviderId { get; set; }
    public long ModelId { get; set; }
    public long? ProviderKeyId { get; set; }
    public long? PromptTemplateId { get; set; }
    public decimal Temperature { get; set; }
    public decimal TopP { get; set; } = 1;
    public int? TopK { get; set; }
    public int? MaxTokens { get; set; }
    public string? StopSequences { get; set; }
    public string ResponseFormat { get; set; } = "json_object";
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; } = 100;
    public int FallbackOrder { get; set; } = 1;
    public int TimeoutSeconds { get; set; } = 30;
}

public class AiSystemConfigResponse
{
    public List<AiProviderDto> Providers { get; set; } = [];
    public List<AiProviderKeyDto> ProviderKeys { get; set; } = [];
    public List<AiModelDto> Models { get; set; } = [];
    public List<AiTaskDto> Tasks { get; set; } = [];
    public List<AiPromptTemplateDto> PromptTemplates { get; set; } = [];
    public List<AiTaskConfigDto> TaskConfigs { get; set; } = [];
}

public class AiRuntimeTaskConfigResponse
{
    public bool IsAvailable { get; set; } = true;
    // Internal runtime endpoint only. Admin DTOs never expose these credentials.
    public List<AiRuntimeTaskConfigResponse> Configs { get; set; } = [];
    public List<AiRuntimeProviderKey> ApiKeys { get; set; } = [];
    public string? StepModel { get; set; }
    public bool SupportsTools { get; set; }
    public long TaskConfigId { get; set; }
    public string TaskCode { get; set; } = string.Empty;
    public string TaskType { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public string Model { get; set; } = string.Empty;
    public long? ProviderKeyId { get; set; }
    public string? ProviderKeyName { get; set; }
    public bool ProviderKeyAutoSelected { get; set; }
    public string? ApiKey { get; set; }
    public decimal Temperature { get; set; }
    public decimal TopP { get; set; }
    public int? TopK { get; set; }
    public int? MaxTokens { get; set; }
    public string? StopSequences { get; set; }
    public string ResponseFormat { get; set; } = string.Empty;
    public int Priority { get; set; }
    public int FallbackOrder { get; set; }
    public int TimeoutSeconds { get; set; }
    public string? SystemPrompt { get; set; }
    public string? UserPromptTemplate { get; set; }
    public string? OutputSchema { get; set; }
}

public class AiRuntimeProviderKey
{
    public long Id { get; set; }
    public string ApiKey { get; set; } = string.Empty;
    public int Priority { get; set; }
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

public sealed class AiVehicleDescriptionSuggestionRequest
{
    [JsonPropertyName("brand_name")]
    public string BrandName { get; set; } = string.Empty;

    [JsonPropertyName("model_name")]
    public string ModelName { get; set; } = string.Empty;

    [JsonPropertyName("variant_name")]
    public string? VariantName { get; set; }

    [JsonPropertyName("vehicle_type")]
    public string VehicleType { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public short Year { get; set; }

    [JsonPropertyName("odometer_km")]
    public int? OdometerKm { get; set; }

    [JsonPropertyName("seat_count")]
    public byte? SeatCount { get; set; }

    [JsonPropertyName("transmission")]
    public string? Transmission { get; set; }

    [JsonPropertyName("fuel_type")]
    public string? FuelType { get; set; }

    [JsonPropertyName("body_type")]
    public string? BodyType { get; set; }

    [JsonPropertyName("bike_type")]
    public string? BikeType { get; set; }

    [JsonPropertyName("engine_capacity")]
    public string? EngineCapacity { get; set; }

    [JsonPropertyName("features")]
    public List<string> Features { get; set; } = [];

    [JsonPropertyName("address")]
    public string? Address { get; set; }

    [JsonPropertyName("area_name")]
    public string? AreaName { get; set; }

    [JsonPropertyName("existing_description")]
    public string? ExistingDescription { get; set; }
}

public sealed class AiVehicleDescriptionSuggestionResponse
{
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

public class AiVehicleBatchReindexRequest
{
    [JsonPropertyName("vehicle_ids")]
    public List<long> VehicleIds { get; set; } = [];

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 100;

    [JsonPropertyName("offset")]
    public int Offset { get; set; }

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
