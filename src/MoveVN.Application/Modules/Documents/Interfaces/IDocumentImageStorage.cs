namespace MoveVN.Application.Modules.Documents.Interfaces;

/// <summary>
/// Streams a sensitive document image through the backend. Implementations must never
/// expose the provider URL or accept arbitrary client-supplied locations.
/// </summary>
public interface IDocumentImageStorage
{
    Task<DocumentImageContent> LoadAsync(string? publicId, string? url, CancellationToken cancellationToken = default);
}

public sealed record DocumentImageContent(byte[] Content, string ContentType);
