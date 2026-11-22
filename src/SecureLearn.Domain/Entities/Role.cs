using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>One of the six fixed roles (table <c>roles</c>). No other role may be created.</summary>
public sealed class Role : IdentityRole<Guid>
{
    public const int DescriptionMaxLength = 300;

    public string Description { get; private set; } = string.Empty;
    public bool IsPrivileged { get; private set; }

    private Role()
    {
    }

    public static Role Create(string name, string description)
    {
        if (name is null || !RoleNames.All.Contains(name))
        {
            throw new DomainException("role.unknown");
        }

        return new Role
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = Guard.Required(description, DescriptionMaxLength, "role.description_invalid"),
            IsPrivileged = RoleNames.Privileged.Contains(name)
        };
    }
}
