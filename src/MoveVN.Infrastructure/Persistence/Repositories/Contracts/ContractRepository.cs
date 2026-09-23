using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories.Contracts;

public class ContractRepository : IContractRepository
{
    private readonly AppDbContext _context;

    public ContractRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => await _context.Contracts.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<Contract?> GetByIdAsNoTrackingAsync(long id, CancellationToken cancellationToken = default)
        => await _context.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Contracts.AsNoTracking()
            .Where(c => c.BookingId == bookingId)
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public async Task<Contract?> GetLatestByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Contracts.AsNoTracking()
            .Where(c => c.BookingId == bookingId)
            .OrderByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> HasLiveContractAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Contracts.AnyAsync(c => c.BookingId == bookingId
            && (c.Status == ContractStatus.Draft
                || c.Status == ContractStatus.PendingSigning
                || c.Status == ContractStatus.Overdue
                || c.Status == ContractStatus.Active), cancellationToken);

    public async Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Contracts.AnyAsync(c => c.BookingId == bookingId
            && c.Status == ContractStatus.Active, cancellationToken);

    public async Task<List<Contract>> GetActiveByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Contracts
            .Where(c => c.BookingId == bookingId
                && (c.Status == ContractStatus.Draft
                    || c.Status == ContractStatus.PendingSigning
                    || c.Status == ContractStatus.Overdue
                    || c.Status == ContractStatus.Active))
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public async Task<ContractSnapshotSource> GetSnapshotSourceAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var booking = await _context.Bookings.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

        if (booking is null)
            return new ContractSnapshotSource();

        var vehicle = await _context.Vehicles.AsNoTracking()
            .Include(v => v.Brand)
            .Include(v => v.Model)
            .Include(v => v.Variant)
            .FirstOrDefaultAsync(v => v.Id == booking.VehicleId, cancellationToken);
        var owner = await _context.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == booking.OwnerId, cancellationToken);
        var customer = await _context.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == booking.CustomerId, cancellationToken);
        var customerProfile = await _context.CustomerProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == booking.CustomerId, cancellationToken);
        var ownerProfile = await _context.CustomerProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == booking.OwnerId, cancellationToken);
        CustomerDriverLicense? customerLicense = null;
        if (vehicle is not null)
        {
            customerLicense = await _context.CustomerDriverLicenses.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == booking.CustomerId && x.VehicleType == vehicle.VehicleType, cancellationToken);
        }
        var surchargeTerms = await _context.BookingSurchargeTerms.AsNoTracking()
            .Where(t => t.BookingId == bookingId)
            .ToListAsync(cancellationToken);
        var pricingDetails = await _context.BookingPricingDetails.AsNoTracking()
            .Where(x => x.BookingId == bookingId)
            .OrderBy(x => x.RentalDate)
            .ToListAsync(cancellationToken);

        return new ContractSnapshotSource
        {
            Booking = booking,
            Vehicle = vehicle,
            Owner = owner,
            Customer = customer,
            CustomerProfile = customerProfile,
            OwnerProfile = ownerProfile,
            CustomerLicense = customerLicense,
            SurchargeTerms = surchargeTerms,
            PricingDetails = pricingDetails,
        };
    }

    public async Task<string?> GetUserEmailByIdAsync(long userId, CancellationToken cancellationToken = default)
        => await _context.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task AddAsync(Contract contract, CancellationToken cancellationToken = default)
        => await _context.Contracts.AddAsync(contract, cancellationToken);

    public void Update(Contract contract)
        => _context.Contracts.Update(contract);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => await _context.SaveChangesAsync(cancellationToken);
}