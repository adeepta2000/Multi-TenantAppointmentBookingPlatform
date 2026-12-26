using Slotly.Domain.Common;

namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// Marks tenant data the availability engine reads (FR-4.2). Saving any change to such a row makes the tenant's
/// cached slots unreachable, by convention: nobody has to remember to invalidate anything (spec §2.3).
/// </summary>
public interface IAffectsAvailability : ITenantEntity;
