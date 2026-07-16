namespace Benlirad.Application.Interfaces;

public interface IExportService
{
    Task<byte[]> GenerateExportZipAsync(DateTime startDate, DateTime endDate);

    /// <summary>
    /// Generates an Excel workbook (.xlsx) with all sale and purchase data
    /// (including bike, customer, prices and the Ankauf/Verkauf link) for the given date range.
    /// </summary>
    Task<byte[]> GenerateExcelAsync(DateTime startDate, DateTime endDate);
}

