using Benlirad.Domain.Entities;

namespace Benlirad.Domain.Interfaces;

public interface IShopSettingsRepository : IRepository<ShopSettings>
{
    Task<ShopSettings?> GetSettingsAsync();
}

