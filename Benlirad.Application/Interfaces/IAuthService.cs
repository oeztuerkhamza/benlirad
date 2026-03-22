using Benlirad.Application.DTOs;

namespace Benlirad.Application.Interfaces;

public interface IAuthService
{
    Task<LoginResponseDto?> LoginAsync(LoginRequestDto request);
    Task<bool> ChangePasswordAsync(int userId, ChangePasswordDto request);
    Task<bool> ChangeUsernameAsync(int userId, ChangeUsernameDto request);
    Task SeedDefaultUserAsync();
}

