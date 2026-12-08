using System.Text.Json;
using NexaDock.Core.Calendar;
using NexaDock.Infrastructure.Calendar;

namespace NexaDock.Tests;

public class OutlookCalendarTests
{
    private static readonly GoogleCalendarInfo Work = new("AAMk1", "Calendar", "#0F6CBD", true, true);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void Maps_a_timed_event_from_utc()
    {
        var e = OutlookCalendarClient.ToEvent(Json("""
            {"id":"ev1","subject":" Standup ","isAllDay":false,"isCancelled":false,
             "start":{"dateTime":"2026-12-08T09:00:00.0000000","timeZone":"UTC"},
             "end":{"dateTime":"2026-12-08T09:15:00.0000000","timeZone":"UTC"},
             "location":{"displayName":"Teams"}}
            """), Work)!;

        Assert.Equal("Standup", e.Title);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), e.Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromMinutes(15), e.End - e.Start);
        Assert.False(e.AllDay);
        Assert.Equal("Teams", e.Location);
        Assert.Equal("#0F6CBD", e.ColorHex);
        Assert.StartsWith("o:", e.Key);
    }

    [Fact]
    public void All_day_event_starts_at_local_midnight()
    {
        var e = OutlookCalendarClient.ToEvent(Json("""
            {"id":"ev2","subject":"Holiday","isAllDay":true,
             "start":{"dateTime":"2026-12-25T00:00:00.0000000","timeZone":"UTC"},
             "end":{"dateTime":"2026-12-26T00:00:00.0000000","timeZone":"UTC"}}
            """), Work)!;

        Assert.True(e.AllDay);
        Assert.Equal(new DateTime(2026, 12, 25), e.Start.LocalDateTime);
        Assert.Equal(new DateTime(2026, 12, 26), e.End.LocalDateTime);
    }

    [Fact]
    public void Cancelled_events_are_skipped()
    {
        Assert.Null(OutlookCalendarClient.ToEvent(Json("""
            {"id":"x","subject":"Gone","isCancelled":true,
             "start":{"dateTime":"2026-12-08T09:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T10:00:00","timeZone":"UTC"}}
            """), Work));
    }

    [Fact]
    public void Client_id_must_be_a_guid()
    {
        Assert.True(OutlookCalendarClient.IsValidClientId("1a2b3c4d-1234-5678-9abc-def012345678"));
        Assert.False(OutlookCalendarClient.IsValidClientId("abc.apps.googleusercontent.com"));
    }
}
