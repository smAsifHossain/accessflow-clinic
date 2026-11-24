using Microsoft.AspNetCore.Identity;

namespace AccessFlow.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser
{
    public required string FullName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
