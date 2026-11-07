using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories.Contracts;

public class ExtensionRequestRepository : IExtensionRequestRepository
{
    private readonly AppDbContext _context;

    public ExtensionRequestRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ExtensionRequest?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => await _context.ExtensionRequests.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<ExtensionRequest?> GetPendingByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.ExtensionRequests.AsNoTracking()
            .Where(x => x.BookingId == bookingId && x.Status == "Pending")
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<ExtensionRequest>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.ExtensionRequests.AsNoTracking()
            .Where(x => x.BookingId == bookingId)
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(ExtensionRequest request, CancellationToken cancellationToken = default)
        => await _context.ExtensionRequests.AddAsync(request, cancellationToken);

    public void Update(ExtensionRequest request)
        => _context.ExtensionRequests.Update(request);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => await _context.SaveChangesAsync(cancellationToken);
}
