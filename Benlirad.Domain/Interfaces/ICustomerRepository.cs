using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface ICustomerRepository : IRepository<Customer>
{
    Task<IEnumerable<Customer>> SearchAsync(string searchTerm);
    Task<Customer?> GetWithDetailsAsync(int id);
    Task<IEnumerable<string>> GetUniqueFirstNamesAsync();
    Task<IEnumerable<string>> GetUniqueLastNamesAsync();
}

