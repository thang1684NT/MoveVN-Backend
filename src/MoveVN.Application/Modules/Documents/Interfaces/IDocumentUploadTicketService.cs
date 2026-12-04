namespace MoveVN.Application.Modules.Documents.Interfaces;

public interface IDocumentUploadTicketService
{
    Task<string> UploadAsync(Stream stream, string fileName, CancellationToken cancellationToken);
    string Resolve(string ticket);
}
