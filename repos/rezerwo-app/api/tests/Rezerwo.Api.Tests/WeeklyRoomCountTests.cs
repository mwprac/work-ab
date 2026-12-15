using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private const string MondayNoon = "2026-11-30T12:00:00Z";
    private const string MondayBeforeSixInWarsaw = "2026-11-30T04:59:00Z";
    private const string Employee = "1";
    private const string WarsawManager = "7";
    private const string Admin = "9";

    [Test]
    public async Task Warsaw_week_includes_its_start_and_excludes_its_end()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts?officeId=1",
            Booking(1, "2026-11-30T05:00:00Z"),
            Booking(2, "2026-12-07T05:00:00Z"),
            Booking(3, "2026-11-30T04:59:00Z"),
            Booking(4, "2026-12-07T04:59:00Z")
        );

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 0, [3] = 0, [4] = 1, [5] = 0 })
        );
    }

    [Test]
    public async Task Lisbon_week_includes_its_start_and_excludes_its_end()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts?officeId=2",
            Booking(7, "2026-11-30T06:00:00Z"),
            Booking(8, "2026-12-07T06:00:00Z"),
            Booking(9, "2026-12-07T05:59:00Z")
        );

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [7] = 1, [8] = 0, [9] = 1 }));
    }

    [Test]
    public async Task Same_instant_counts_in_Warsaw_but_not_in_Lisbon()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts",
            Booking(1, "2026-11-30T05:30:00Z"),
            Booking(7, "2026-11-30T05:30:00Z")
        );

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1, [2] = 0, [3] = 0, [4] = 0, [5] = 0, [7] = 0, [8] = 0, [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Monday_before_six_local_belongs_to_previous_week()
    {
        var counts = await WeeklyCounts(
            MondayBeforeSixInWarsaw,
            "/admin/rooms/weekly-counts",
            Booking(1, "2026-11-23T05:00:00Z"),
            Booking(2, "2026-11-30T05:00:00Z"),
            Booking(3, "2026-11-23T04:59:00Z"),
            Booking(4, "2026-11-30T04:30:00Z"),
            Booking(7, "2026-11-30T05:30:00Z"),
            Booking(8, "2026-11-23T05:30:00Z"),
            Booking(9, "2026-11-23T06:00:00Z")
        );

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1, [2] = 0, [3] = 0, [4] = 1, [5] = 0, [7] = 1, [8] = 0, [9] = 1,
                }
            )
        );
    }

    [Test]
    public async Task Booking_started_before_week_and_overlapping_it_is_not_counted()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts?officeId=1",
            Booking(1, "2026-11-30T04:00:00Z", hours: 3),
            Booking(2, "2026-11-30T05:00:00Z", hours: 3)
        );

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 0, [4] = 0, [5] = 0 })
        );
    }

    [Test]
    public async Task Cancelled_bookings_are_not_counted_and_rooms_without_bookings_report_zero()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts",
            Booking(1, "2026-12-01T09:00:00Z", status: "cancelled"),
            Booking(2, "2026-12-01T09:00:00Z", status: "cancelled"),
            Booking(2, "2026-12-02T09:00:00Z"),
            Booking(2, "2026-12-03T09:00:00Z"),
            Booking(6, "2026-12-02T09:00:00Z"),
            Booking(8, "2026-12-02T09:00:00Z", status: "cancelled")
        );

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 0, [2] = 2, [3] = 0, [4] = 0, [5] = 0, [7] = 0, [8] = 0, [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Admin_office_filter_returns_only_rooms_of_that_office_with_their_counts()
    {
        var counts = await WeeklyCounts(
            MondayNoon,
            "/admin/rooms/weekly-counts?officeId=2",
            Booking(1, "2026-12-01T09:00:00Z"),
            Booking(8, "2026-12-01T09:00:00Z"),
            Booking(8, "2026-12-04T09:00:00Z")
        );

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [7] = 0, [8] = 2, [9] = 0 }));
    }

    [Test]
    public async Task Response_contains_room_office_and_weekly_count()
    {
        using var app = await StartApp(MondayNoon, Booking(7, "2026-12-01T09:00:00Z"));
        using var client = CreateClient(app, Admin);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>(
            "/admin/rooms/weekly-counts?officeId=2"
        );

        Assert.That(
            rooms!.Select(r => r.ToString()),
            Is.EqualTo(
                new[]
                {
                    """{"room_id":7,"office_id":2,"weekly_booking_count":1}""",
                    """{"room_id":8,"office_id":2,"weekly_booking_count":0}""",
                    """{"room_id":9,"office_id":2,"weekly_booking_count":0}""",
                }
            )
        );
    }

    [Test]
    public async Task Admin_sees_rooms_of_all_offices()
    {
        var rooms = await WeeklyCountRooms(
            Admin,
            "/admin/rooms/weekly-counts",
            Booking(2, "2026-12-01T09:00:00Z"),
            Booking(9, "2026-12-01T09:00:00Z")
        );

        Assert.That(
            rooms,
            Is.EqualTo(
                new[] { (1, 1, 0), (2, 1, 1), (3, 1, 0), (4, 1, 0), (5, 1, 0), (7, 2, 0), (8, 2, 0), (9, 2, 1) }
            )
        );
    }

    [TestCase("/admin/rooms/weekly-counts")]
    [TestCase("/admin/rooms/weekly-counts?officeId=1")]
    public async Task Office_manager_sees_only_rooms_of_own_office(string path)
    {
        var rooms = await WeeklyCountRooms(
            WarsawManager,
            path,
            Booking(2, "2026-12-01T09:00:00Z"),
            Booking(9, "2026-12-01T09:00:00Z")
        );

        Assert.That(
            rooms,
            Is.EqualTo(new[] { (1, 1, 0), (2, 1, 1), (3, 1, 0), (4, 1, 0), (5, 1, 0) })
        );
    }

    [Test]
    public async Task Office_manager_asking_for_other_office_is_forbidden()
    {
        using var app = await StartApp(MondayNoon);
        using var client = CreateClient(app, WarsawManager);

        using var response = await client.GetAsync("/admin/rooms/weekly-counts?officeId=2");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Employee_is_forbidden()
    {
        using var app = await StartApp(MondayNoon);
        using var client = CreateClient(app, Employee);

        using var response = await client.GetAsync("/admin/rooms/weekly-counts");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [TestCase(null)]
    [TestCase("999")]
    [TestCase("abc")]
    public async Task Missing_or_unknown_user_is_rejected_like_other_admin_routes(string? userId)
    {
        using var app = await StartApp(MondayNoon);
        using var client = app.CreateClient();
        if (userId is not null)
            client.DefaultRequestHeaders.Add("X-User-Id", userId);

        using var counts = await client.GetAsync("/admin/rooms/weekly-counts");
        using var create = await client.PostAsJsonAsync(
            "/admin/rooms",
            new { officeId = 1, name = "Nowa", capacity = 4, hourlyRateMinor = 4000 }
        );

        Assert.That(counts.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(counts.StatusCode, Is.EqualTo(create.StatusCode));
    }

    [TestCase(Employee)]
    [TestCase(WarsawManager)]
    public async Task Rooms_list_does_not_expose_weekly_count(string userId)
    {
        using var app = await StartApp(MondayNoon, Booking(1, "2026-12-01T09:00:00Z"));
        using var client = CreateClient(app, userId);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms");

        Assert.That(rooms, Is.Not.Empty);
        Assert.That(
            rooms!.Select(r => r.EnumerateObject().Select(p => p.Name).Order().ToArray()),
            Has.All.EqualTo(
                new[] { "capacity", "equipment", "hourly_rate_minor", "id", "is_active", "name", "office_id" }
            )
        );
    }

    [Test]
    public async Task Availability_response_does_not_contain_weekly_count()
    {
        using var app = await StartApp(MondayNoon, Booking(1, "2026-12-02T09:00:00Z"));
        using var client = CreateClient(app, Employee);

        var slots = await client.GetFromJsonAsync<JsonElement[]>(
            "/rooms/1/availability?date=2026-12-02"
        );

        Assert.That(slots, Has.Length.EqualTo(1));
        Assert.That(
            slots![0].EnumerateObject().Select(p => p.Name),
            Is.EquivalentTo(new[] { "startsAtUtc", "endsAtUtc" })
        );
    }

    private static async Task<Dictionary<int, int>> WeeklyCounts(
        string now,
        string path,
        params TestBooking[] bookings
    )
    {
        using var app = await StartApp(now, bookings);
        var rooms = await GetWeeklyCounts(app, Admin, path);
        return rooms.ToDictionary(r => r.Room, r => r.Count);
    }

    private static async Task<(int Room, int Office, int Count)[]> WeeklyCountRooms(
        string userId,
        string path,
        params TestBooking[] bookings
    )
    {
        using var app = await StartApp(MondayNoon, bookings);
        return await GetWeeklyCounts(app, userId, path);
    }

    private static async Task<(int Room, int Office, int Count)[]> GetWeeklyCounts(
        ApiFactory app,
        string userId,
        string path
    )
    {
        using var client = CreateClient(app, userId);
        using var response = await client.GetAsync(path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var rooms = await response.Content.ReadFromJsonAsync<JsonElement[]>();
        return rooms!
            .Select(r => (
                r.GetProperty("room_id").GetInt32(),
                r.GetProperty("office_id").GetInt32(),
                r.GetProperty("weekly_booking_count").GetInt32()
            ))
            .ToArray();
    }

    private static async Task<ApiFactory> StartApp(string now, params TestBooking[] bookings)
    {
        var app = new ApiFactory();
        app.Clock.AdjustTime(DateTimeOffset.Parse(now));
        using (app.CreateClient()) { }
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");
        foreach (var b in bookings)
            await c.ExecuteAsync(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                    + "created_at_utc,cancelled_at_utc) VALUES(@room,1,1,'Test',1,@start,@end,"
                    + "@status,1000,0,@created,@cancelled)",
                new
                {
                    room = b.Room,
                    start = b.Start,
                    end = b.Start.AddHours(b.Hours),
                    status = b.Status,
                    created = b.Start.AddDays(-2),
                    cancelled = b.Status == "cancelled" ? b.Start.AddHours(-1) : (DateTime?)null,
                }
            );
        return app;
    }

    private static HttpClient CreateClient(ApiFactory app, string userId)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", userId);
        return client;
    }

    private static TestBooking Booking(
        int room,
        string startsAtUtc,
        int hours = 1,
        string status = "confirmed"
    ) =>
        new(
            room,
            DateTimeOffset.Parse(startsAtUtc).UtcDateTime,
            hours,
            status
        );

    private sealed record TestBooking(int Room, DateTime Start, int Hours, string Status);
}
