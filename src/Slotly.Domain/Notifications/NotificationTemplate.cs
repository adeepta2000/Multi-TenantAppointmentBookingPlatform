using Slotly.Domain.Common;

namespace Slotly.Domain.Notifications;

// Enums are stored as TINYINT. Values are explicit and never renumbered.

public enum NotificationChannel : byte
{
    Email = 1,
    Sms = 2,
    WhatsApp = 3,
}

public enum WhatsAppTemplateStatus : byte
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Rejected = 4,
}

/// <summary>The notification events (FR-8.2). Keys are stable: they are stored on templates and settings.</summary>
public static class NotificationEvents
{
    public const string BookingConfirmed = "booking.confirmed";
    public const string BookingRescheduled = "booking.rescheduled";
    public const string BookingCancelled = "booking.cancelled";
    public const string Reminder24h = "booking.reminder_24h";
    public const string Reminder2h = "booking.reminder_2h";
    public const string VisitThankYou = "visit.thank_you";
    public const string WaitlistSlotAvailable = "waitlist.slot_available";
    public const string StaffDailyDigest = "staff.daily_digest";
    public const string DepositReceipt = "deposit.receipt";

    public const int MaxKeyLength = 60;

    public static IReadOnlyList<string> All { get; } =
    [
        BookingConfirmed, BookingRescheduled, BookingCancelled, Reminder24h, Reminder2h,
        VisitThankYou, WaitlistSlotAvailable, StaffDailyDigest, DepositReceipt,
    ];

    public static string Validate(string? key) =>
        key is not null && All.Contains(key, StringComparer.Ordinal)
            ? key
            : throw new DomainException("notification.event", $"'{key}' is not a known notification event.");
}

/// <summary>
/// A tenant's message template for one event on one channel (FR-8.5). Every tenant gets its own copy of
/// the platform defaults at signup (<see cref="DefaultNotificationTemplates"/>), so editing one never
/// touches another tenant's, and templates stay ordinary tenant-scoped rows under the query filter.
/// </summary>
public sealed class NotificationTemplate : AuditableEntity, ITenantEntity
{
    public const int MaxSubjectLength = 200;
    public const int MaxBodyLength = 4000;
    public const int MaxWhatsAppNameLength = 100;

    private NotificationTemplate()
    {
    }

    public long TenantId { get; set; }
    public string EventKey { get; private set; } = null!;
    public NotificationChannel Channel { get; private set; }

    /// <summary>Email only.</summary>
    public string? Subject { get; private set; }

    /// <summary>Named placeholders (<c>{{customer.firstName}}</c>); WhatsApp uses positional <c>{{1}}</c>.</summary>
    public string Body { get; private set; } = null!;

    /// <summary>WhatsApp only: the Meta template name, which needs Meta's approval before it can be sent.</summary>
    public string? WhatsAppTemplateName { get; private set; }

    public WhatsAppTemplateStatus? WhatsAppTemplateStatus { get; private set; }
    public bool IsActive { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static NotificationTemplate Create(
        string eventKey,
        NotificationChannel channel,
        string? subject,
        string body,
        string? whatsAppTemplateName = null)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new DomainException("notification.channel", "Unknown notification channel.");
        }

        var isWhatsApp = channel == NotificationChannel.WhatsApp;
        return new NotificationTemplate
        {
            EventKey = NotificationEvents.Validate(eventKey),
            Channel = channel,
            Subject = channel == NotificationChannel.Email
                ? Text.Required(subject, MaxSubjectLength, "notification.subject", "Email subject")
                : null,
            Body = Text.Required(body, MaxBodyLength, "notification.body", "Message body"),
            WhatsAppTemplateName = isWhatsApp
                ? Text.Required(whatsAppTemplateName, MaxWhatsAppNameLength, "notification.whatsapp_name", "WhatsApp template name")
                : null,

            // A WhatsApp template cannot be sent until Meta approves it, so it starts as an inactive draft.
            WhatsAppTemplateStatus = isWhatsApp ? Notifications.WhatsAppTemplateStatus.Draft : null,
            IsActive = !isWhatsApp,
        };
    }
}

/// <summary>Which channel a tenant uses for which event, and when (FR-8.1). Offsets are minutes from the booking start.</summary>
public sealed class NotificationSetting : AuditableEntity, ITenantEntity
{
    private NotificationSetting()
    {
    }

    public long TenantId { get; set; }
    public string EventKey { get; private set; } = null!;
    public NotificationChannel Channel { get; private set; }
    public bool IsEnabled { get; private set; }

    /// <summary>Minutes relative to the booking start (−1440 = 24 hours before). Null for immediate events.</summary>
    public int? OffsetMinutes { get; private set; }

    public static NotificationSetting Create(string eventKey, NotificationChannel channel, bool isEnabled, int? offsetMinutes = null) =>
        Enum.IsDefined(channel)
            ? new NotificationSetting
            {
                EventKey = NotificationEvents.Validate(eventKey),
                Channel = channel,
                IsEnabled = isEnabled,
                OffsetMinutes = offsetMinutes,
            }
            : throw new DomainException("notification.channel", "Unknown notification channel.");
}
