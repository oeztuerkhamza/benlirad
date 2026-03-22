using Benlirad.Application.DTOs;

namespace Benlirad.Application.Interfaces;

public interface IArchiveService
{
    Task<IEnumerable<ArchiveSearchResultDto>> SearchAsync(string query);
    Task<ArchiveBicycleHistoryDto?> GetBicycleHistoryAsync(int bicycleId);
}

