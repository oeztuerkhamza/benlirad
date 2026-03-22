using Benlirad.Application.DTOs;

namespace Benlirad.Application.Interfaces;

public interface IDashboardService
{
    Task<DashboardDto> GetDashboardAsync();
}

