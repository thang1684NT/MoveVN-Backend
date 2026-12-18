using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class CustomerDriverLicenseRepository : ICustomerDriverLicenseRepository
{
    private readonly AppDbContext _context;

    public CustomerDriverLicenseRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<List<CustomerDriverLicense>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        return _context.CustomerDriverLicenses
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.VehicleType)
            .ToListAsync(cancellationToken);
    }

    public Task<CustomerDriverLicense?> GetByUserIdAndVehicleTypeAsync(long userId, string vehicleType, CancellationToken cancellationToken = default)
    {
        return _context.CustomerDriverLicenses
            .FirstOrDefaultAsync(x => x.UserId == userId && x.VehicleType == vehicleType, cancellationToken);
    }

    public Task<CustomerDriverLicense?> GetByVerificationRequestIdAsync(long verificationRequestId, CancellationToken cancellationToken = default)
    {
        return _context.CustomerDriverLicenses
            .FirstOrDefaultAsync(x => x.VerificationRequestId == verificationRequestId, cancellationToken);
    }

    public Task<List<CustomerDriverLicense>> GetWithMissingExpiryDateAsync(int take, CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(take, 1, 500);
        return _context.CustomerDriverLicenses
            .Where(x => x.LicenseExpiryDate == null
                && (x.LicenseExpiryStatus == null || x.LicenseExpiryStatus != "Unlimited"))
            .OrderBy(x => x.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> HasAnyVerifiedAsync(long userId, CancellationToken cancellationToken = default)
    {
        return _context.CustomerDriverLicenses.AnyAsync(x => x.UserId == userId, cancellationToken);
    }

    public Task<bool> HasAnyOtherThanVerificationRequestAsync(long userId, long verificationRequestId, CancellationToken cancellationToken = default)
    {
        return _context.CustomerDriverLicenses.AnyAsync(
            x => x.UserId == userId && x.VerificationRequestId != verificationRequestId,
            cancellationToken);
    }

    public async Task AddAsync(CustomerDriverLicense license, CancellationToken cancellationToken = default)
    {
        await _context.CustomerDriverLicenses.AddAsync(license, cancellationToken);
    }

    public void Update(CustomerDriverLicense license)
    {
        _context.CustomerDriverLicenses.Update(license);
    }

    public void Remove(CustomerDriverLicense license)
    {
        _context.CustomerDriverLicenses.Remove(license);
    }
}
