using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;
using Xunit;

namespace MoveVN.Tests;

public partial class ContractServiceTests
{
    private const string CustomerName = "Nguyễn Văn Ẩn";
    private const string CustomerAddress = "Số 1 Nguyễn Huệ, Quận 1, TP. Hồ Chí Minh";
    private const string OwnerAddress = "12 Lê Lợi, Hà Nội";

    private static AesEncryptionService RealEncryption() => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "contract-snapshot-test-secret",
            ["ENCRYPTION_WRITE_GCM"] = "true"
        }).Build());

    private static async Task<(AppDbContext Context, ContractService Service, IEncryptionService Encryption)> CreateEncryptedServiceAsync()
    {
        var encryption = RealEncryption();
        var (context, service, _, _, _, _) = CreateService(encryption: encryption);

        var customerProfile = await context.CustomerProfiles.SingleAsync(profile => profile.UserId == CustomerId);
        customerProfile.VerifiedFullName = encryption.Encrypt(CustomerName);
        customerProfile.Address = encryption.Encrypt(CustomerAddress);

        var ownerProfile = await context.CustomerProfiles.SingleAsync(profile => profile.UserId == OwnerId);
        ownerProfile.Address = encryption.Encrypt(OwnerAddress);

        await context.SaveChangesAsync();
        return (context, service, encryption);
    }

    [Fact]
    public async Task CreateContract_StoresCiphertextSnapshot_AndReadsPersonalDataBack()
    {
        var (context, service, _) = await CreateEncryptedServiceAsync();

        var created = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        var saved = await context.Contracts.AsNoTracking().SingleAsync(contract => contract.Id == created.Id);
        saved.DataSnapshotJson.Should().StartWith("mvn2:");
        saved.DataSnapshotJson.Should().NotContain(CustomerName);
        saved.DataSnapshotJson.Should().NotContain(CustomerAddress);
        saved.DataSnapshotJson.Should().NotContain(OwnerAddress);

        var content = await service.GetContentAsync(saved.Id);

        content.Data.Should().NotBeNull();
        content.Data!.Customer.FullName.Should().Be(CustomerName);
        content.Data.Customer.Address.Should().Be(CustomerAddress);
        content.Data.Owner.Address.Should().Be(OwnerAddress);
    }

    [Fact]
    public async Task LegacyPlaintextSnapshot_RemainsReadableAndIsNotRewrittenOnRead()
    {
        var (context, service, encryption) = await CreateEncryptedServiceAsync();
        var created = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        var saved = await context.Contracts.AsNoTracking().SingleAsync(contract => contract.Id == created.Id);
        var snapshot = JsonSerializer.Deserialize<ContractSnapshot>(
            encryption.Decrypt(saved.DataSnapshotJson)!, SnapshotJsonOptions)!;
        snapshot.Customer.FullName = "Khách Hàng Cũ";
        var legacyPlaintext = JsonSerializer.Serialize(snapshot, SnapshotJsonOptions);

        saved.DataSnapshotJson = legacyPlaintext;
        context.Contracts.Update(saved);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var content = await service.GetContentAsync(saved.Id);

        content.Data.Should().NotBeNull();
        content.Data!.Customer.FullName.Should().Be("Khách Hàng Cũ");
        content.Data.Customer.Address.Should().Be(CustomerAddress);
        context.ChangeTracker.Clear();
        (await context.Contracts.AsNoTracking().SingleAsync(contract => contract.Id == saved.Id))
            .DataSnapshotJson.Should().Be(legacyPlaintext);
    }

    [Fact]
    public async Task ExtensionSnapshot_KeepsEncryptedStorage_AndDecryptedContent()
    {
        var (context, service, _) = await CreateEncryptedServiceAsync();
        var created = await service.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();

        var active = await context.Contracts.AsNoTracking().SingleAsync(contract => contract.Id == created.Id);
        active.Status = ContractStatus.Active;
        context.Contracts.Update(active);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await PreparePaidBookingForExtensionAsync(context);

        var extension = await service.CreateExtensionAsync(active.Id, 5, OwnerId);
        context.ChangeTracker.Clear();

        var savedExtension = await context.Contracts.AsNoTracking().SingleAsync(contract => contract.Id == extension.Id);
        savedExtension.DataSnapshotJson.Should().StartWith("mvn2:");

        var content = await service.GetContentAsync(savedExtension.Id);
        content.Data.Should().NotBeNull();
        content.Data!.Customer.FullName.Should().Be(CustomerName);
        content.Data.Customer.Address.Should().Be(CustomerAddress);
    }
}
