using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Documents.Interfaces;

namespace MoveVN.Infrastructure.Services;

public sealed class DocumentUploadTicketService(ICloudinaryService cloudinary, ICurrentUserContext user,
    IConfiguration configuration) : IDocumentUploadTicketService
{
    private readonly DocumentReferenceProtector _protector = new(configuration);
    private sealed record Ticket(long UserId, DateTime Expires, string Reference);

    public async Task<string> UploadAsync(Stream stream, string fileName, CancellationToken cancellationToken)
    {
        var userId = user.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);
        var result = await cloudinary.UploadAsync(stream, fileName, $"movevn/private/admin/{userId}/registration", cancellationToken);
        var reference = CloudinaryDocumentReference.Parse(result.Url, configuration["CLOUDINARY_CLOUD_NAME"] ?? "", result.PublicId);
        return "docupload1:" + _protector.Protect(JsonSerializer.Serialize(new Ticket(userId, DateTime.UtcNow.AddHours(2), reference.Encode())));
    }

    public string Resolve(string ticket)
    {
        try
        {
            if (!ticket.StartsWith("docupload1:", StringComparison.Ordinal)) throw new FormatException();
            var data = JsonSerializer.Deserialize<Ticket>(_protector.Unprotect(ticket[11..]));
            if (data is null || data.UserId != user.UserId || data.Expires <= DateTime.UtcNow) throw new FormatException();
            return data.Reference;
        }
        catch { throw new AppException(ErrorCode.VALIDATION_ERROR, ["Upload the registration document again."]); }
    }
}
