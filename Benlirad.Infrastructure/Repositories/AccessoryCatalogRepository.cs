using Benlirad.Domain.Entities;
using Benlirad.Domain.Interfaces;
using Benlirad.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Benlirad.Infrastructure.Repositories;

public class AccessoryCatalogRepository : Repository<AccessoryCatalog>, IAccessoryCatalogRepository
{
    public AccessoryCatalogRepository(BenliradDbContext context) : base(context) { }

    public async Task<IEnumerable<AccessoryCatalog>> GetActiveAsync()
    {
        return await _dbSet
            .Where(a => a.Aktiv)
            .OrderBy(a => a.Bezeichnung)
            .ToListAsync();
    }

    public async Task<IEnumerable<AccessoryCatalog>> SearchAsync(string query)
    {
        var term = query.ToLower();
        return await _dbSet
            .Where(a => a.Aktiv && (
                a.Bezeichnung.ToLower().Contains(term) ||
                (a.Kategorie != null && a.Kategorie.ToLower().Contains(term))))
            .OrderBy(a => a.Bezeichnung)
            .Take(10)
            .ToListAsync();
    }
}

