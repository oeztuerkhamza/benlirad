using Benlirad.Application.DTOs;

namespace Benlirad.Application.Interfaces;

public interface IShopSettingsService
{
    Task<ShopSettingsDto?> GetSettingsAsync();
    Task<ShopSettingsDto> UpdateSettingsAsync(UpdateShopSettingsDto dto);
    Task<ShopSettingsDto> UploadLogoAsync(UploadLogoDto dto);
    Task DeleteLogoAsync();
    Task<ShopSettingsDto> UploadOwnerSignatureAsync(UploadSignatureDto dto);
    Task DeleteOwnerSignatureAsync();
}

