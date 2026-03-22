using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface IAccessoryCatalogRepository : IRepository<AccessoryCatalog>
{
    Task<IEnumerable<AccessoryCatalog>> GetActiveAsync();
    Task<IEnumerable<AccessoryCatalog>> SearchAsync(string query);
}

