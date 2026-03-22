using System.Linq.Expressions;
using Benlirad.Domain.Entities;
using Benlirad.Domain.Enums;
using Benlirad.Domain.Interfaces;
using Benlirad.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Benlirad.Infrastructure.Repositories;

public class ReservationRepository : Repository<Reservation>, IReservationRepository
{
    public ReservationRepository(BenliradDbContext context) : base(context) { }

    public async Task<Reservation?> GetWithDetailsAsync(int id)
    {
        return await _dbSet
            .Include(r => r.Bicycle)
            .Include(r => r.Customer)
            .Include(r => r.Sale)
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<Reservation?> GetActiveByBicycleIdAsync(int bicycleId)
    {
        return await _dbSet
            .Include(r => r.Bicycle)
            .Include(r => r.Customer)
            .FirstOrDefaultAsync(r => r.BicycleId == bicycleId && r.Status == ReservationStatus.Active);
    }

    public async Task<IEnumerable<Reservation>> GetExpiredReservationsAsync()
    {
        var now = DateTime.UtcNow;
        return await _dbSet
            .Include(r => r.Bicycle)
            .Where(r => r.Status == ReservationStatus.Active && r.AblaufDatum < now)
            .ToListAsync();
    }

    public async Task<string> GenerateReservierungsNummerAsync()
    {
        var today = DateTime.UtcNow;
        var prefix = $"RES-{today:yyyyMMdd}";
        var count = await _dbSet.CountAsync(r => r.ReservierungsNummer.StartsWith(prefix));
        return $"{prefix}-{(count + 1):D3}";
    }

    public override async Task<IEnumerable<Reservation>> GetAllAsync()
    {
        return await _dbSet
            .Include(r => r.Bicycle)
            .Include(r => r.Customer)
            .OrderByDescending(r => r.ReservierungsDatum)
            .ToListAsync();
    }

    public async Task<(IEnumerable<Reservation> Items, int TotalCount)> GetPaginatedAsync(
        int page, int pageSize,
        Expression<Func<Reservation, bool>>? predicate = null)
    {
        var query = _dbSet
            .Include(r => r.Bicycle)
            .Include(r => r.Customer)
            .AsQueryable();

        if (predicate != null)
            query = query.Where(predicate);

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderByDescending(r => r.ReservierungsDatum)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }
}

