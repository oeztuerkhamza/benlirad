namespace Benlirad.Application.Interfaces;

public interface IExportService
{
    Task<byte[]> GenerateExportZipAsync(DateTime startDate, DateTime endDate);
}

