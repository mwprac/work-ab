using Dapper;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

public sealed class WeeklyBookingCounter(Db db, TimeProvider time)
{
    public async Task<IReadOnlyList<RoomWeeklyCount>> ForActiveRooms(int? officeId)
    {
        await using var c = db.Open();
        var rooms = (
            await c.QueryAsync<ActiveRoomRow>(
                "SELECT r.id,r.office_id,o.time_zone FROM rooms r "
                    + "JOIN offices o ON o.id=r.office_id "
                    + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1 "
                    + "ORDER BY r.id",
                new { officeId }
            )
        ).ToList();
        var now = time.GetUtcNow();
        var counts = new Dictionary<int, int>();
        foreach (var office in rooms.Select(r => (r.office_id, r.time_zone)).Distinct())
        {
            var (start, end) = CurrentWeekUtc(
                now,
                TimeZoneInfo.FindSystemTimeZoneById(office.time_zone)
            );
            var rows = await c.QueryAsync<RoomCountRow>(
                "SELECT b.room_id,COUNT(*) booking_count FROM bookings b "
                    + "JOIN rooms r ON r.id=b.room_id WHERE r.office_id=@officeId "
                    + "AND b.status='confirmed' AND b.starts_at_utc >= @start "
                    + "AND b.starts_at_utc < @end GROUP BY b.room_id",
                new { officeId = office.office_id, start, end }
            );
            foreach (var row in rows)
                counts[row.room_id] = row.booking_count;
        }
        return rooms
            .Select(r => new RoomWeeklyCount(r.id, r.office_id, counts.GetValueOrDefault(r.id)))
            .ToList();
    }

    private static (DateTime Start, DateTime End) CurrentWeekUtc(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var day = FinanceWeek.LocalDay(now, zone);
        var week = WeekUtc(day, zone);
        return now.UtcDateTime < week.Start ? WeekUtc(day.AddDays(-7), zone) : week;
    }

    private static (DateTime Start, DateTime End) WeekUtc(DateOnly day, TimeZoneInfo zone)
    {
        var (start, end) = FinanceWeek.Bounds(day, zone);
        return (
            TimeZoneInfo.ConvertTimeToUtc(start, zone),
            TimeZoneInfo.ConvertTimeToUtc(end, zone)
        );
    }
}

file sealed record ActiveRoomRow(int id, int office_id, string time_zone);

file sealed record RoomCountRow(int room_id, int booking_count);
