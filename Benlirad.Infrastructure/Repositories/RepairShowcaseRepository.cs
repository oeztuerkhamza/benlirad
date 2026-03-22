using Benlirad.Domain.Entities;
using Benlirad.Domain.Interfaces;
using Benlirad.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Benlirad.Infrastructure.Repositories;

public class RepairShowcaseRepository : Repository<RepairShowcase>, IRepairShowcaseRepository
{
    public RepairShowcaseRepository(BenliradDbContext context) : base(context) { }

    public async Task<IEnumerable<RepairShowcase>> GetAllWithImagesAsync()
    {
        return await _dbSet
            .Include(r => r.Images.OrderBy(i => i.SortOrder))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<RepairShowcase>> GetAllActiveAsync()
    {
        return await _dbSet
            .Where(r => r.IsActive)
            .Include(r => r.Images.OrderBy(i => i.SortOrder))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    public async Task<RepairShowcase?> GetWithImagesAsync(int id)
    {
        return await _dbSet
            .Include(r => r.Images.OrderBy(i => i.SortOrder))
            .FirstOrDefaultAsync(r => r.Id == id);
    }
}

