using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Throwaway;

// THROWAWAY — phase 1 scaffolding only.
// ProbeCustomer and ProbeNote exist so the isolation layers (query filters, interceptor, architecture
// test, cross-tenant tests) have tenant-scoped data to operate on before the real entities exist.
// Phase 3/7 replace them with Customers, Services, Staff etc.; drop these types and their tables then.

public sealed class ProbeCustomer : AuditableEntity, ITenantEntity
{
    private readonly List<ProbeNote> _notes = [];

    private ProbeCustomer()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;

    /// <summary>Unique per tenant, mirroring the real Customers rule (BR-16).</summary>
    public string Phone { get; private set; } = null!;

    public IReadOnlyCollection<ProbeNote> Notes => _notes;

    public static ProbeCustomer Create(string name, string phone, DateTimeOffset nowUtc) => new()
    {
        PublicId = PublicIds.NewUlid(nowUtc),
        Name = name,
        Phone = phone,
    };

    public void Rename(string name) => Name = name;

    public ProbeNote AddNote(string text)
    {
        var note = new ProbeNote(text);
        _notes.Add(note);
        return note;
    }
}

public sealed class ProbeNote : AuditableEntity, ITenantEntity
{
    private ProbeNote()
    {
    }

    internal ProbeNote(string text) => Text = text;

    public long TenantId { get; set; }
    public long ProbeCustomerId { get; private set; }
    public string Text { get; private set; } = null!;
}
