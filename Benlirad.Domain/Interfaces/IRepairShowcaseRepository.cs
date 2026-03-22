using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface IRepairShowcaseRepository : IRepository<RepairShowcase>
{
    Task<IEnumerable<RepairShowcase>> GetAllWithImagesAsync();
    Task<IEnumerable<RepairShowcase>> GetAllActiveAsync();
    Task<RepairShowcase?> GetWithImagesAsync(int id);
}

