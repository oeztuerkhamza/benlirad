using System.IO.Compression;
using Benlirad.Application.Interfaces;
using Benlirad.Domain.Entities;
using Benlirad.Domain.Interfaces;
using ClosedXML.Excel;

namespace Benlirad.Application.Services;

public class ExportService : IExportService
{
    private readonly IPurchaseRepository _purchaseRepository;
    private readonly ISaleRepository _saleRepository;
    private readonly IReturnRepository _returnRepository;
    private readonly IExpenseRepository _expenseRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IPdfService _pdfService;
    private readonly string _uploadsPath;

    public ExportService(
        IPurchaseRepository purchaseRepository,
        ISaleRepository saleRepository,
        IReturnRepository returnRepository,
        IExpenseRepository expenseRepository,
        IInvoiceRepository invoiceRepository,
        IPdfService pdfService,
        string uploadsPath)
    {
        _purchaseRepository = purchaseRepository;
        _saleRepository = saleRepository;
        _returnRepository = returnRepository;
        _expenseRepository = expenseRepository;
        _invoiceRepository = invoiceRepository;
        _pdfService = pdfService;
        _uploadsPath = uploadsPath;
    }

    public async Task<byte[]> GenerateExportZipAsync(DateTime startDate, DateTime endDate)
    {
        using var memoryStream = new MemoryStream();
        using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
        {
            // 1. Kaufbelege (Purchase receipts)
            var purchases = await _purchaseRepository.FindAsync(p =>
                p.Kaufdatum >= startDate && p.Kaufdatum <= endDate);
            foreach (var purchase in purchases)
            {
                var pdf = await _pdfService.GenerateKaufbelegAsync(purchase.Id);
                var fileName = $"Kaufbelege/Kaufbeleg_{purchase.BelegNummer ?? purchase.Id.ToString()}_{purchase.Kaufdatum:yyyy-MM-dd}.pdf";
                var entry = archive.CreateEntry(SanitizeFileName(fileName));
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(pdf);
            }

            // 2. Verkaufsbelege (Sales receipts) - with purchase price included in PDF
            var sales = await _saleRepository.FindAsync(s =>
                s.Verkaufsdatum >= startDate && s.Verkaufsdatum <= endDate);
            foreach (var sale in sales)
            {
                var pdf = await _pdfService.GenerateVerkaufsbelegAsync(sale.Id, includeAnkaufPreis: true);
                var fileName = $"Verkaufsbelege/Verkaufsbeleg_{sale.BelegNummer}_{sale.Verkaufsdatum:yyyy-MM-dd}.pdf";
                var entry = archive.CreateEntry(SanitizeFileName(fileName));
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(pdf);
            }

            // 3. Rückgabebelege (Return receipts)
            var returns = await _returnRepository.FindAsync(r =>
                r.Rueckgabedatum >= startDate && r.Rueckgabedatum <= endDate);
            foreach (var ret in returns)
            {
                var pdf = await _pdfService.GenerateRueckgabebelegAsync(ret.Id);
                var fileName = $"Rueckgabebelege/Rueckgabebeleg_{ret.BelegNummer}_{ret.Rueckgabedatum:yyyy-MM-dd}.pdf";
                var entry = archive.CreateEntry(SanitizeFileName(fileName));
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(pdf);
            }

            // 4. Ausgaben (Expense uploaded documents)
            var expenses = await _expenseRepository.GetByDateRangeAsync(startDate, endDate);
            foreach (var expense in expenses)
            {
                if (string.IsNullOrEmpty(expense.BelegDatei))
                    continue;

                // BelegDatei stores path like "/uploads/expenses/1/file.pdf"
                // _uploadsPath points to the "uploads" directory, so strip "/uploads/" prefix
                var relativePath = expense.BelegDatei.TrimStart('/');
                if (relativePath.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
                    relativePath = relativePath.Substring("uploads/".Length);
                var filePath = Path.Combine(_uploadsPath, relativePath);
                if (!File.Exists(filePath))
                    continue;

                var ext = Path.GetExtension(filePath);
                var fileName = $"Ausgaben/Ausgabe_{expense.BelegNummer ?? expense.Id.ToString()}_{expense.Datum:yyyy-MM-dd}{ext}";
                var entry = archive.CreateEntry(SanitizeFileName(fileName));
                using var entryStream = entry.Open();
                using var fileStream = File.OpenRead(filePath);
                await fileStream.CopyToAsync(entryStream);
            }

            // 5. Rechnungen (Invoices)
            var allInvoices = await _invoiceRepository.GetAllAsync();
            var invoices = allInvoices.Where(i => i.Datum >= startDate && i.Datum <= endDate);
            foreach (var invoice in invoices)
            {
                var pdf = await _pdfService.GenerateRechnungAsync(invoice.Id);
                var fileName = $"Rechnungen/Rechnung_{invoice.RechnungsNummer}_{invoice.Datum:yyyy-MM-dd}.pdf";
                var entry = archive.CreateEntry(SanitizeFileName(fileName));
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(pdf);
            }
        }

        return memoryStream.ToArray();
    }

    public async Task<byte[]> GenerateExcelAsync(DateTime startDate, DateTime endDate)
    {
        // Load everything once (with navigation properties) so we can resolve the
        // Ankauf <-> Verkauf link even when the linked receipt falls outside the range.
        var allSales = (await _saleRepository.GetAllAsync()).ToList();
        var allPurchases = (await _purchaseRepository.GetAllAsync()).ToList();

        // Lookups for the cross-links.
        var purchaseById = allPurchases
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        var saleByPurchaseId = allSales
            .Where(s => s.PurchaseId.HasValue)
            .GroupBy(s => s.PurchaseId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.Verkaufsdatum).First());

        var sales = allSales
            .Where(s => s.Verkaufsdatum >= startDate && s.Verkaufsdatum <= endDate)
            .OrderBy(s => s.Verkaufsdatum)
            .ToList();
        var purchases = allPurchases
            .Where(p => p.Kaufdatum >= startDate && p.Kaufdatum <= endDate)
            .OrderBy(p => p.Kaufdatum)
            .ToList();

        using var workbook = new XLWorkbook();

        BuildSalesSheet(workbook, sales, purchaseById);
        BuildPurchasesSheet(workbook, purchases, saleByPurchaseId);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void BuildSalesSheet(
        XLWorkbook workbook,
        IReadOnlyList<Sale> sales,
        IReadOnlyDictionary<int, Purchase> purchaseById)
    {
        var ws = workbook.Worksheets.Add("Verkäufe");
        var headers = new[]
        {
            "Beleg-Nr", "Verkaufsdatum", "Marke", "Modell", "Rahmennummer", "Rahmengröße",
            "Farbe", "Reifengröße", "Typ", "Art", "Zustand",
            "Käufer Vorname", "Käufer Nachname", "Straße", "Hausnr.", "PLZ", "Stadt",
            "Telefon", "E-Mail",
            "Verkaufspreis", "Rabatt", "Zubehör", "Gesamtbetrag",
            "Zahlungsart", "Zahlungen (Details)", "Garantie", "Garantiebedingungen",
            "Ankauf Beleg-Nr", "Ankaufpreis", "Gewinn", "Notizen"
        };
        WriteHeader(ws, headers);

        var row = 2;
        foreach (var sale in sales)
        {
            var bike = sale.Bicycle;
            var buyer = sale.Buyer;
            var zubehoer = sale.Accessories?.Sum(a => a.Gesamtpreis) ?? 0m;

            Purchase? linkedPurchase = null;
            if (sale.PurchaseId.HasValue)
                purchaseById.TryGetValue(sale.PurchaseId.Value, out linkedPurchase);

            var col = 1;
            ws.Cell(row, col++).Value = sale.BelegNummer;
            SetDate(ws.Cell(row, col++), sale.Verkaufsdatum);
            ws.Cell(row, col++).Value = bike?.Marke;
            ws.Cell(row, col++).Value = bike?.Modell;
            ws.Cell(row, col++).Value = bike?.Rahmennummer;
            ws.Cell(row, col++).Value = bike?.Rahmengroesse;
            ws.Cell(row, col++).Value = bike?.Farbe;
            ws.Cell(row, col++).Value = bike?.Reifengroesse;
            ws.Cell(row, col++).Value = bike?.Fahrradtyp;
            ws.Cell(row, col++).Value = bike?.Art;
            ws.Cell(row, col++).Value = bike?.Zustand.ToString();
            ws.Cell(row, col++).Value = buyer?.Vorname;
            ws.Cell(row, col++).Value = buyer?.Nachname;
            ws.Cell(row, col++).Value = buyer?.Strasse;
            ws.Cell(row, col++).Value = buyer?.Hausnummer;
            ws.Cell(row, col++).Value = buyer?.PLZ;
            ws.Cell(row, col++).Value = buyer?.Stadt;
            ws.Cell(row, col++).Value = buyer?.Telefon;
            ws.Cell(row, col++).Value = buyer?.Email;
            SetMoney(ws.Cell(row, col++), sale.Preis);
            SetMoney(ws.Cell(row, col++), sale.Rabatt);
            SetMoney(ws.Cell(row, col++), zubehoer);
            SetMoney(ws.Cell(row, col++), sale.Gesamtbetrag);
            ws.Cell(row, col++).Value = sale.Zahlungsart.ToString();
            ws.Cell(row, col++).Value = FormatPayments(sale);
            ws.Cell(row, col++).Value = sale.Garantie ? "Ja" : "Nein";
            ws.Cell(row, col++).Value = sale.GarantieBedingungen;
            ws.Cell(row, col++).Value = linkedPurchase?.BelegNummer;
            if (linkedPurchase != null)
            {
                SetMoney(ws.Cell(row, col++), linkedPurchase.Preis);
                SetMoney(ws.Cell(row, col++), sale.Gesamtbetrag - linkedPurchase.Preis);
            }
            else
            {
                col += 2; // leave Ankaufpreis + Gewinn empty
            }
            ws.Cell(row, col++).Value = sale.Notizen;

            row++;
        }

        FinalizeSheet(ws, headers.Length, row - 1);
    }

    private static void BuildPurchasesSheet(
        XLWorkbook workbook,
        IReadOnlyList<Purchase> purchases,
        IReadOnlyDictionary<int, Sale> saleByPurchaseId)
    {
        var ws = workbook.Worksheets.Add("Ankäufe");
        var headers = new[]
        {
            "Beleg-Nr", "Kaufdatum", "Marke", "Modell", "Rahmennummer", "Rahmengröße",
            "Farbe", "Reifengröße", "Typ", "Art", "Zustand",
            "Verkäufer Vorname", "Verkäufer Nachname", "Straße", "Hausnr.", "PLZ", "Stadt",
            "Telefon", "E-Mail", "Steuernummer",
            "Ankaufpreis", "VK-Vorschlag", "Anzeige-Nr", "Zahlungsart",
            "Verkauft", "Verkauf Beleg-Nr", "Verkaufspreis", "Verkaufsdatum", "Notizen"
        };
        WriteHeader(ws, headers);

        var row = 2;
        foreach (var purchase in purchases)
        {
            var bike = purchase.Bicycle;
            var seller = purchase.Seller;
            saleByPurchaseId.TryGetValue(purchase.Id, out var linkedSale);

            var col = 1;
            ws.Cell(row, col++).Value = purchase.BelegNummer;
            SetDate(ws.Cell(row, col++), purchase.Kaufdatum);
            ws.Cell(row, col++).Value = bike?.Marke;
            ws.Cell(row, col++).Value = bike?.Modell;
            ws.Cell(row, col++).Value = bike?.Rahmennummer;
            ws.Cell(row, col++).Value = bike?.Rahmengroesse;
            ws.Cell(row, col++).Value = bike?.Farbe;
            ws.Cell(row, col++).Value = bike?.Reifengroesse;
            ws.Cell(row, col++).Value = bike?.Fahrradtyp;
            ws.Cell(row, col++).Value = bike?.Art;
            ws.Cell(row, col++).Value = bike?.Zustand.ToString();
            ws.Cell(row, col++).Value = seller?.Vorname;
            ws.Cell(row, col++).Value = seller?.Nachname;
            ws.Cell(row, col++).Value = seller?.Strasse;
            ws.Cell(row, col++).Value = seller?.Hausnummer;
            ws.Cell(row, col++).Value = seller?.PLZ;
            ws.Cell(row, col++).Value = seller?.Stadt;
            ws.Cell(row, col++).Value = seller?.Telefon;
            ws.Cell(row, col++).Value = seller?.Email;
            ws.Cell(row, col++).Value = seller?.Steuernummer;
            SetMoney(ws.Cell(row, col++), purchase.Preis);
            if (purchase.VerkaufspreisVorschlag.HasValue)
                SetMoney(ws.Cell(row, col++), purchase.VerkaufspreisVorschlag.Value);
            else
                col++;
            ws.Cell(row, col++).Value = purchase.AnzeigeNr;
            ws.Cell(row, col++).Value = purchase.Zahlungsart.ToString();
            ws.Cell(row, col++).Value = linkedSale != null ? "Ja" : "Nein";
            ws.Cell(row, col++).Value = linkedSale?.BelegNummer;
            if (linkedSale != null)
            {
                SetMoney(ws.Cell(row, col++), linkedSale.Gesamtbetrag);
                SetDate(ws.Cell(row, col++), linkedSale.Verkaufsdatum);
            }
            else
            {
                col += 2; // leave Verkaufspreis + Verkaufsdatum empty
            }
            ws.Cell(row, col++).Value = purchase.Notizen;

            row++;
        }

        FinalizeSheet(ws, headers.Length, row - 1);
    }

    private static void WriteHeader(IXLWorksheet ws, string[] headers)
    {
        for (var i = 0; i < headers.Length; i++)
            ws.Cell(1, i + 1).Value = headers[i];

        var headerRange = ws.Range(1, 1, 1, headers.Length);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#6366F1");
        headerRange.Style.Font.FontColor = XLColor.White;
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static void FinalizeSheet(IXLWorksheet ws, int columnCount, int lastRow)
    {
        var headerRange = ws.Range(1, 1, 1, columnCount);
        headerRange.SetAutoFilter();
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, columnCount).AdjustToContents();
        // Cap overly wide columns (e.g. long notes) for readability.
        foreach (var column in ws.Columns(1, columnCount))
        {
            if (column.Width > 45)
                column.Width = 45;
        }
    }

    private static void SetMoney(IXLCell cell, decimal value)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "#,##0.00 €";
    }

    private static void SetDate(IXLCell cell, DateTime value)
    {
        cell.Value = value;
        cell.Style.DateFormat.Format = "dd.MM.yyyy";
    }

    private static string FormatPayments(Sale sale)
    {
        if (sale.Zahlungen == null || sale.Zahlungen.Count == 0)
            return string.Empty;

        return string.Join(
            ", ",
            sale.Zahlungen.Select(z => $"{z.Zahlungsart}: {z.Betrag:0.00} €"));
    }

    private static string SanitizeFileName(string fileName)
    {
        // Replace characters that are invalid in file names but keep path separators
        var invalid = Path.GetInvalidFileNameChars().Where(c => c != '/' && c != '\\');
        foreach (var c in invalid)
        {
            fileName = fileName.Replace(c, '_');
        }
        return fileName;
    }
}

