namespace MoveVN.Application.Common.Interfaces;

/// <summary>
/// Dịch máy qua Azure Translator (Text Translation REST API).
/// Key đọc từ env <c>AZURE_TRANSLATOR_KEY</c> / <c>AZURE_TRANSLATOR_REGION</c> /
/// <c>AZURE_TRANSLATOR_ENDPOINT</c> — không cấu hình thì <see cref="IsConfigured"/> = false.
/// </summary>
public interface IAzureTranslatorClient
{
    bool IsConfigured { get; }

    /// <summary>
    /// Dịch <paramref name="text"/> sang <paramref name="targetLanguage"/> (mặc định sourceLanguage = vi).
    /// Throw <see cref="System.InvalidOperationException"/> nếu chưa cấu hình,
    /// <see cref="System.Net.Http.HttpRequestException"/> nếu Azure trả lỗi.
    /// </summary>
    Task<string> TranslateAsync(string text, string targetLanguage, string sourceLanguage = "vi", CancellationToken cancellationToken = default);
}
