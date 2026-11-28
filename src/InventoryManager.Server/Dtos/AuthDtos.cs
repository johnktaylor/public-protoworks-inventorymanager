namespace InventoryManager.Server.Dtos;

/// <summary>Body of <c>POST /api/auth/login</c>.</summary>
internal sealed record LoginRequest(string? UserName, string? Password);

/// <summary>Body of <c>POST /api/auth/change-password</c>.</summary>
internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>Body of <c>GET /api/auth/me</c>.</summary>
internal sealed record AuthenticatedUserDto(Guid Id, string UserName);
