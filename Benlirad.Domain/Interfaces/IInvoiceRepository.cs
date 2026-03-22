using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface IInvoiceRepository : IRepository<Invoice>
{
    Task<IEnumerable<Invoice>> SearchAsync(string query);
    Task<string> GetNextRechnungsNummerAsync();
}

