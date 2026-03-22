using Benlirad.Application.DTOs;

namespace Benlirad.Application.Interfaces;

public interface IStatisticsService
{
    Task<StatisticsDto> GetStatisticsAsync(DateTime startDate, DateTime endDate);
}

