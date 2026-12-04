using Microsoft.AspNetCore.Identity;

namespace BeverageService.Infrastructure.Identity;

public sealed class Employee : IdentityUser<Guid>
{
    public Employee()
    {
        Id = Guid.NewGuid();
    }

    public string DisplayName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
