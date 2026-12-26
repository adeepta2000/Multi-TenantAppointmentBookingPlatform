using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Bookings;

public enum Gender : byte
{
    Female = 1,
    Male = 2,
    Other = 3,
}

/// <summary>
/// A customer of ONE business, recognised by mobile number (BR-16, FR-7.1). The same person at two businesses is two
/// records, and neither business can learn of the other's: nothing here is shared or matched across tenants.
/// </summary>
public sealed class Customer : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 100;
    public const int MaxBlockReasonLength = 300;

    private Customer()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string FirstName { get; private set; } = null!;
    public string LastName { get; private set; } = null!;

    /// <summary>E.164, see <see cref="MobileNumber"/>. Unique within the tenant.</summary>
    public string Phone { get; private set; } = null!;

    public string? Email { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public Gender? Gender { get; private set; }
    public string? Notes { get; private set; }
    public string? TagsJson { get; private set; }
    public long? PreferredStaffId { get; private set; }
    public bool AcceptsMarketing { get; private set; }

    // Counters, changed only by single UPDATE statements ("+ 1"), so two bookings at once both count.
    public int TotalBookings { get; private set; }
    public int CompletedBookings { get; private set; }
    public int NoShowCount { get; private set; }
    public decimal TotalSpent { get; private set; }
    public DateTime? LastVisitAtUtc { get; private set; }

    /// <summary>FR-7.5: may not book online. Staff can still book for them.</summary>
    public bool IsBlocked { get; private set; }

    public string? BlockReason { get; private set; }

    /// <param name="phone">Already normalised.</param>
    public static Customer Create(string phone, string? firstName, string? lastName, string? email, DateTimeOffset nowUtc) => new()
    {
        PublicId = PublicIds.NewUlid(nowUtc),
        Phone = phone,
        FirstName = Text.Required(firstName, MaxNameLength, "customer.first_name", "First name"),
        LastName = Text.Optional(lastName, MaxNameLength, "customer.last_name", "Last name") ?? string.Empty,
        Email = string.IsNullOrWhiteSpace(email) ? null : EmailAddress.Normalize(email, "customer.email"),
    };

    public void Block(string? reason)
    {
        IsBlocked = true;
        BlockReason = Text.Optional(reason, MaxBlockReasonLength, "customer.block_reason", "Block reason");
    }
}
