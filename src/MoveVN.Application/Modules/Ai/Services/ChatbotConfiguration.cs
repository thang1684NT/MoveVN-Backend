using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Ai.Services;

public static class ChatbotConfiguration
{
    public static IReadOnlyList<string> Errors(AiTaskConfig config, AiProviderKey? key, bool requireKey = true)
    {
        var errors = new List<string>();
        if (config.Task?.IsEnabled != true) errors.Add("Enable the vehicle_chatbot task.");
        if (config.Provider?.IsEnabled != true || config.Provider.Code is not ("groq" or "gemini" or "openrouter" or "orcarouter" or "cerebras"))
            errors.Add("Select an enabled Groq, Gemini, OpenRouter, OrcaRouter or Cerebras provider.");
        if ((config.Provider?.Code is "orcarouter" or "cerebras") &&
            (!Uri.TryCreate(config.Provider.BaseUrl, UriKind.Absolute, out var baseUrl) ||
             (baseUrl.Scheme != Uri.UriSchemeHttp && baseUrl.Scheme != Uri.UriSchemeHttps) ||
             string.IsNullOrWhiteSpace(baseUrl.Host)))
            errors.Add($"Configure a valid HTTP(S) Base URL for the {(config.Provider.Code == "cerebras" ? "Cerebras" : "OrcaRouter")} provider.");
        if (config.Model == null || !config.Model.IsEnabled || config.Model.ProviderId != config.ProviderId
            || config.Model.ModelType != "chat" || !config.Model.SupportsJson)
            errors.Add("Select an enabled chat model with JSON support belonging to this provider.");
        if (requireKey && (key == null || !key.IsActive || key.ProviderId != config.ProviderId || string.IsNullOrWhiteSpace(key.ApiKeyEncrypted)))
            errors.Add("Select an active API key belonging to this provider, or add one for automatic selection.");
        if (config.PromptTemplateId.HasValue && (config.PromptTemplate == null || !config.PromptTemplate.IsActive || config.PromptTemplate.TaskId != config.TaskId))
            errors.Add("Select an active prompt belonging to vehicle_chatbot.");
        if (config.ResponseFormat != "json_object") errors.Add("Chatbot requires json_object response format.");
        if (config.TimeoutSeconds is < 1 or > 30) errors.Add("Chatbot timeout must be between 1 and 30 seconds per model call.");
        if (config.Temperature is < 0 or > 2 || config.TopP is <= 0 or > 1) errors.Add("Temperature must be 0-2 and Top P must be greater than 0 and at most 1.");
        if (config.MaxTokens is <= 0 or > 32768 || config.MaxTokens > config.Model?.MaxOutputTokens)
            errors.Add("Max tokens must be 1-32768 and cannot exceed the model output limit.");
        return errors;
    }
}
