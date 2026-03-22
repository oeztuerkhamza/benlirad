using Benlirad.Domain.Entities;
using Benlirad.Domain.Interfaces;
using Benlirad.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Benlirad.Infrastructure.Repositories;

public class ShopSettingsRepository : Repository<ShopSettings>, IShopSettingsRepository
{
    public ShopSettingsRepository(BenliradDbContext context) : base(context) { }

    public async Task<ShopSettings?> GetSettingsAsync()
    {
        // Always return the first (and typically only) settings record
        return await _dbSet.FirstOrDefaultAsync();
    }
}

