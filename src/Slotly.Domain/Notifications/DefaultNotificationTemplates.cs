namespace Slotly.Domain.Notifications;

/// <summary>
/// The templates and channel settings every new tenant starts with, so confirmations and reminders work
/// from the first booking without the owner writing a word (FR-1.1, the five-minute signup).
/// <para>
/// Email is on for the customer-facing events. SMS is written but off, because it spends credits. WhatsApp
/// templates are created as inactive drafts: Meta must approve each one before it can be sent (spec §2.7),
/// which is an onboarding step, not something signup can do.
/// </para>
/// Placeholders: <c>{{customer.firstName}}</c>, <c>{{service.name}}</c>, <c>{{staff.name}}</c>,
/// <c>{{booking.start}}</c> (in the location's zone), <c>{{business.name}}</c>, <c>{{booking.manageUrl}}</c>.
/// </summary>
public static class DefaultNotificationTemplates
{
    public sealed record TemplateSeed(string EventKey, NotificationChannel Channel, string? Subject, string Body, string? WhatsAppTemplateName = null);

    public sealed record SettingSeed(string EventKey, NotificationChannel Channel, bool IsEnabled, int? OffsetMinutes);

    public static IReadOnlyList<TemplateSeed> Templates { get; } =
    [
        new(NotificationEvents.BookingConfirmed, NotificationChannel.Email,
            "You're booked: {{service.name}} at {{business.name}}",
            "Hi {{customer.firstName}},\n\nYour {{service.name}} with {{staff.name}} is confirmed for {{booking.start}}.\n\n" +
            "Need to change it? {{booking.manageUrl}}\n\nSee you soon,\n{{business.name}}"),
        new(NotificationEvents.BookingConfirmed, NotificationChannel.Sms, null,
            "{{business.name}}: {{service.name}} confirmed for {{booking.start}}. Manage: {{booking.manageUrl}}"),
        new(NotificationEvents.BookingConfirmed, NotificationChannel.WhatsApp, null,
            "Hi {{1}}, your {{2}} appointment at {{3}} is confirmed for {{4}}.", "booking_confirmed"),

        new(NotificationEvents.BookingRescheduled, NotificationChannel.Email,
            "Moved: {{service.name}} is now {{booking.start}}",
            "Hi {{customer.firstName}},\n\nYour {{service.name}} at {{business.name}} has moved to {{booking.start}}.\n\n" +
            "Manage your booking: {{booking.manageUrl}}"),
        new(NotificationEvents.BookingRescheduled, NotificationChannel.Sms, null,
            "{{business.name}}: your {{service.name}} has moved to {{booking.start}}. Manage: {{booking.manageUrl}}"),

        new(NotificationEvents.BookingCancelled, NotificationChannel.Email,
            "Cancelled: {{service.name}} on {{booking.start}}",
            "Hi {{customer.firstName}},\n\nYour {{service.name}} at {{business.name}} on {{booking.start}} has been cancelled.\n\n" +
            "We hope to see you another time."),
        new(NotificationEvents.BookingCancelled, NotificationChannel.Sms, null,
            "{{business.name}}: your {{service.name}} on {{booking.start}} has been cancelled."),

        new(NotificationEvents.Reminder24h, NotificationChannel.Email,
            "Tomorrow: {{service.name}} at {{business.name}}",
            "Hi {{customer.firstName}},\n\nA reminder that your {{service.name}} with {{staff.name}} is at {{booking.start}}.\n\n" +
            "Can't make it? Please let us know: {{booking.manageUrl}}"),
        new(NotificationEvents.Reminder24h, NotificationChannel.Sms, null,
            "Reminder from {{business.name}}: {{service.name}} at {{booking.start}}. Can't make it? {{booking.manageUrl}}"),
        new(NotificationEvents.Reminder24h, NotificationChannel.WhatsApp, null,
            "Hi {{1}}, a reminder of your {{2}} appointment at {{3}} on {{4}}.", "booking_reminder"),

        new(NotificationEvents.Reminder2h, NotificationChannel.Sms, null,
            "{{business.name}}: see you at {{booking.start}} for your {{service.name}}."),

        new(NotificationEvents.VisitThankYou, NotificationChannel.Email,
            "Thanks for visiting {{business.name}}",
            "Hi {{customer.firstName}},\n\nThank you for coming in for your {{service.name}}. We'd love to see you again."),

        new(NotificationEvents.WaitlistSlotAvailable, NotificationChannel.Email,
            "A slot opened up at {{business.name}}",
            "Hi {{customer.firstName}},\n\nA {{service.name}} slot is free at {{booking.start}}. Claim it before someone else does: {{booking.manageUrl}}"),
        new(NotificationEvents.WaitlistSlotAvailable, NotificationChannel.Sms, null,
            "{{business.name}}: a {{service.name}} slot opened at {{booking.start}}. Claim it: {{booking.manageUrl}}"),

        new(NotificationEvents.StaffDailyDigest, NotificationChannel.Email,
            "Your day at {{business.name}}",
            "Good morning {{staff.name}},\n\nHere are today's appointments.\n\n{{digest.appointments}}"),

        new(NotificationEvents.DepositReceipt, NotificationChannel.Email,
            "Deposit received for {{service.name}}",
            "Hi {{customer.firstName}},\n\nWe've received your deposit of {{payment.amount}} for {{service.name}} on {{booking.start}}."),
    ];

    public static IReadOnlyList<SettingSeed> Settings { get; } =
    [
        new(NotificationEvents.BookingConfirmed, NotificationChannel.Email, true, null),
        new(NotificationEvents.BookingRescheduled, NotificationChannel.Email, true, null),
        new(NotificationEvents.BookingCancelled, NotificationChannel.Email, true, null),
        new(NotificationEvents.Reminder24h, NotificationChannel.Email, true, -1440),
        new(NotificationEvents.Reminder2h, NotificationChannel.Sms, false, -120),
        new(NotificationEvents.VisitThankYou, NotificationChannel.Email, false, 120),
        new(NotificationEvents.WaitlistSlotAvailable, NotificationChannel.Email, true, null),
        new(NotificationEvents.StaffDailyDigest, NotificationChannel.Email, true, null),
        new(NotificationEvents.DepositReceipt, NotificationChannel.Email, true, null),
        new(NotificationEvents.BookingConfirmed, NotificationChannel.Sms, false, null),
        new(NotificationEvents.Reminder24h, NotificationChannel.Sms, false, -1440),
        new(NotificationEvents.BookingConfirmed, NotificationChannel.WhatsApp, false, null),
        new(NotificationEvents.Reminder24h, NotificationChannel.WhatsApp, false, -1440),
    ];
}
