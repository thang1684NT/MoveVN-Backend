namespace MoveVN.Application.Common.Interfaces;

public interface IEncryptionService
{
    string? Encrypt(string? plainText);

    string? Decrypt(string? cipherTextBase64);

    // Sensitive document references must never be written as plaintext. Implementations may
    // normalize a Cloudinary URL/public id before encrypting it, and must be idempotent.
    string? ProtectDocument(string? value) => value;
}
