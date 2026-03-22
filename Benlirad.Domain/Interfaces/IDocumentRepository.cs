using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface IDocumentRepository : IRepository<Document>
{
    Task<IEnumerable<Document>> GetByBicycleIdAsync(int bicycleId);
    Task<IEnumerable<Document>> GetByPurchaseIdAsync(int purchaseId);
    Task<IEnumerable<Document>> GetBySaleIdAsync(int saleId);
}

