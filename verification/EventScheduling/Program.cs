using OvertimeHotel.HRM.Core.Policies;

static void Check(DateTimeOffset now, DateOnly eventDate, bool expected)
{
    var actual = HotelEventRules.CanCreateOn(eventDate, now);
    if (actual != expected)
        throw new Exception($"{now:O}, event {eventDate}: expected {expected}, got {actual}");
}

// Saturday 31 October 2026, at the 17:00 cutoff in Vietnam (UTC+7 = 10:00 UTC).
var before = new DateTimeOffset(2026, 10, 31, 9, 59, 59, TimeSpan.Zero);
var cutoff = new DateTimeOffset(2026, 10, 31, 10, 0, 0, TimeSpan.Zero);
var sunday = new DateTimeOffset(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);
Check(before, new DateOnly(2026, 11, 1), false);
Check(before, new DateOnly(2026, 11, 2), true);
Check(before, new DateOnly(2026, 11, 8), true);
Check(cutoff, new DateOnly(2026, 11, 8), false);
Check(cutoff, new DateOnly(2026, 11, 9), true);
Check(sunday, new DateOnly(2026, 11, 8), false);
Check(sunday, new DateOnly(2026, 11, 9), true);
Check(new DateTimeOffset(2026, 11, 2, 3, 0, 0, TimeSpan.Zero), new DateOnly(2026, 11, 8), false);
Check(new DateTimeOffset(2026, 11, 2, 3, 0, 0, TimeSpan.Zero), new DateOnly(2026, 11, 9), true);
Check(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero), new DateOnly(2027, 1, 4), true);
Console.WriteLine("Event scheduling cutoff checks passed.");
