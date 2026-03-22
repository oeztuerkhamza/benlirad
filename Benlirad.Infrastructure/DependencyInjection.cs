using Benlirad.Application.Interfaces;
using Benlirad.Domain.Interfaces;
using Benlirad.Infrastructure.Data;
using Benlirad.Infrastructure.Repositories;
using Benlirad.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Benlirad.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Database
        services.AddDbContext<BenliradDbContext>(options =>
            options.UseSqlite(
                configuration.GetConnectionString("DefaultConnection")));

        // Repositories
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IBicycleRepository, BicycleRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<IPurchaseRepository, PurchaseRepository>();
        services.AddScoped<ISaleRepository, SaleRepository>();
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IReturnRepository, ReturnRepository>();
        services.AddScoped<IShopSettingsRepository, ShopSettingsRepository>();
        services.AddScoped<IAccessoryCatalogRepository, AccessoryCatalogRepository>();
        services.AddScoped<IReservationRepository, ReservationRepository>();
        services.AddScoped<IExpenseRepository, ExpenseRepository>();
        services.AddScoped<IKleinanzeigenListingRepository, KleinanzeigenListingRepository>();
        services.AddScoped<INeueFahrradRepository, NeueFahrradRepository>();
        services.AddScoped<IRepairShowcaseRepository, RepairShowcaseRepository>();
        services.AddScoped<IHomepageAccessoryRepository, HomepageAccessoryRepository>();

        // Services
        services.AddScoped<IBicycleService, Benlirad.Application.Services.BicycleService>();
        services.AddScoped<ICustomerService, Benlirad.Application.Services.CustomerService>();
        services.AddScoped<IPurchaseService, Benlirad.Application.Services.PurchaseService>();
        services.AddScoped<ISaleService, Benlirad.Application.Services.SaleService>();
        services.AddScoped<IDocumentService, Benlirad.Application.Services.DocumentService>();
        services.AddScoped<IDashboardService, Benlirad.Application.Services.DashboardService>();
        services.AddScoped<IStatisticsService, Benlirad.Application.Services.StatisticsService>();
        services.AddScoped<IReturnService, Benlirad.Application.Services.ReturnService>();
        services.AddScoped<IShopSettingsService, Benlirad.Application.Services.ShopSettingsService>();
        services.AddScoped<IAccessoryCatalogService, Benlirad.Application.Services.AccessoryCatalogService>();
        services.AddScoped<IReservationService, Benlirad.Application.Services.ReservationService>();
        services.AddScoped<IExpenseService, Benlirad.Application.Services.ExpenseService>();
        services.AddScoped<IKleinanzeigenService, Benlirad.Application.Services.KleinanzeigenService>();
        services.AddScoped<INeueFahrradService, Benlirad.Application.Services.NeueFahrradService>();
        services.AddScoped<IRepairShowcaseService, Benlirad.Application.Services.RepairShowcaseService>();
        services.AddScoped<IHomepageAccessoryService, Benlirad.Application.Services.HomepageAccessoryService>();
        services.AddScoped<IInvoiceRepository, Benlirad.Infrastructure.Repositories.InvoiceRepository>();
        services.AddScoped<IInvoiceService, Benlirad.Application.Services.InvoiceService>();
        services.AddScoped<IKleinanzeigenScraperService, KleinanzeigenScraperService>();
        services.AddSingleton<KleinanzeigenSyncCoordinator>();
        services.AddScoped<IArchiveService, Benlirad.Application.Services.ArchiveService>();
        services.AddScoped<IAuthService, Benlirad.Infrastructure.Services.AuthService>();
        services.AddScoped<IPdfService, PdfService>();
        services.AddScoped<IExportService>(sp =>
        {
            var uploadsPath = configuration["FileStorage:BasePath"]
                ?? Path.Combine(Directory.GetCurrentDirectory(), "uploads");
            if (!Path.IsPathRooted(uploadsPath))
                uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), uploadsPath);
            return new Benlirad.Application.Services.ExportService(
                sp.GetRequiredService<IPurchaseRepository>(),
                sp.GetRequiredService<ISaleRepository>(),
                sp.GetRequiredService<IReturnRepository>(),
                sp.GetRequiredService<IExpenseRepository>(),
                sp.GetRequiredService<IInvoiceRepository>(),
                sp.GetRequiredService<IPdfService>(),
                uploadsPath);
        });
        services.AddScoped<IFileStorageService>(sp =>
        {
            var basePath = configuration["FileStorage:BasePath"]
                ?? Path.Combine(Directory.GetCurrentDirectory(), "uploads");
            if (!Path.IsPathRooted(basePath))
                basePath = Path.Combine(Directory.GetCurrentDirectory(), basePath);
            return new FileStorageService(basePath);
        });

        services.AddScoped<IBackupService>(sp =>
        {
            var dbContext = sp.GetRequiredService<BenliradDbContext>();
            var uploadsPath = configuration["FileStorage:BasePath"]
                ?? Path.Combine(Directory.GetCurrentDirectory(), "uploads");
            if (!Path.IsPathRooted(uploadsPath))
                uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), uploadsPath);

            // Extract DB path from connection string
            var connString = configuration.GetConnectionString("DefaultConnection") ?? "";
            var dbPath = connString.Replace("Data Source=", "").Trim();
            if (!Path.IsPathRooted(dbPath))
                dbPath = Path.Combine(Directory.GetCurrentDirectory(), dbPath);

            return new BackupService(dbContext, uploadsPath, dbPath);
        });

        return services;
    }
}

