using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Commute.Infrastructure.Persistence;

public sealed partial class CommuteDbContext(DbContextOptions<CommuteDbContext> options) : DbContext(options)
{
    private const string GtfsSchema = "gtfs";
    private const string RealtimeSchema = "realtime";

    public DbSet<GtfsFeed> Feeds => Set<GtfsFeed>();
    public DbSet<GtfsAgency> Agencies => Set<GtfsAgency>();
    public DbSet<GtfsRoute> Routes => Set<GtfsRoute>();
    public DbSet<GtfsStop> Stops => Set<GtfsStop>();
    public DbSet<GtfsTrip> Trips => Set<GtfsTrip>();
    public DbSet<GtfsStopTime> StopTimes => Set<GtfsStopTime>();
    public DbSet<GtfsCalendar> Calendars => Set<GtfsCalendar>();
    public DbSet<GtfsCalendarDate> CalendarDates => Set<GtfsCalendarDate>();
    public DbSet<GtfsShape> Shapes => Set<GtfsShape>();
    public DbSet<GtfsTransfer> Transfers => Set<GtfsTransfer>();
    public DbSet<Footpath> Footpaths => Set<Footpath>();
    public DbSet<GeocodingLookup> GeocodingLookups => Set<GeocodingLookup>();
    public DbSet<LiveSnapshot> LiveSnapshots => Set<LiveSnapshot>();
    public DbSet<LiveTripDelay> LiveTripDelays => Set<LiveTripDelay>();
    public DbSet<LiveVehicle> LiveVehicles => Set<LiveVehicle>();
    public DbSet<LiveServiceAlerts> LiveServiceAlerts => Set<LiveServiceAlerts>();
    public DbSet<RouteDelayHistory> DelayHistory => Set<RouteDelayHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");

        modelBuilder.Entity<GtfsFeed>(feed =>
        {
            feed.ToTable("feeds", GtfsSchema);

            // At most one active feed
            feed.HasIndex(f => f.IsActive).IsUnique().HasFilter("is_active");
        });

        // No foreign keys: they would be checked for each of the millions of rows COPY loads. The importer
        // checks references once, before it activates a feed.
        modelBuilder.Entity<GtfsAgency>().ToTable("agencies", GtfsSchema).HasKey(a => new { a.FeedId, a.AgencyId });
        modelBuilder.Entity<GtfsRoute>().ToTable("routes", GtfsSchema).HasKey(r => new { r.FeedId, r.RouteId });
        modelBuilder.Entity<GtfsStop>(stop =>
        {
            stop.ToTable("stops", GtfsSchema).HasKey(s => new { s.FeedId, s.StopId });
            stop.Property(s => s.Location).HasColumnType("geometry(Point,4326)");

            // The migration adds a second GiST index on location::geography, which EF can't describe
            stop.HasIndex(s => s.Location).HasMethod("gist");
        });
        modelBuilder.Entity<GtfsTrip>(trip =>
        {
            trip.ToTable("trips", GtfsSchema).HasKey(t => new { t.FeedId, t.TripId });
            trip.HasIndex(t => new { t.FeedId, t.RouteId });
        });
        modelBuilder.Entity<GtfsStopTime>().ToTable("stop_times", GtfsSchema)
            .HasKey(s => new { s.FeedId, s.TripId, s.StopSequence });
        modelBuilder.Entity<GtfsCalendar>().ToTable("calendars", GtfsSchema).HasKey(c => new { c.FeedId, c.ServiceId });
        modelBuilder.Entity<GtfsCalendarDate>().ToTable("calendar_dates", GtfsSchema)
            .HasKey(c => new { c.FeedId, c.ServiceId, c.Date });
        modelBuilder.Entity<GtfsShape>(shape =>
        {
            shape.ToTable("shapes", GtfsSchema).HasKey(s => new { s.FeedId, s.ShapeId });
            shape.Property(s => s.Path).HasColumnType("geometry(LineString,4326)");
        });
        modelBuilder.Entity<GtfsTransfer>(transfer =>
        {
            transfer.ToTable("transfers", GtfsSchema).HasKey(t => new { t.FeedId, t.Id });
            transfer.Property(t => t.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<Footpath>().ToTable("footpaths", GtfsSchema)
            .HasKey(f => new { f.FeedId, f.FromStopId, f.ToStopId });

        modelBuilder.Entity<GeocodingLookup>(lookup =>
        {
            lookup.ToTable("lookups", "geocoding").HasKey(l => l.Query);
            lookup.Property(l => l.Places).HasColumnType("jsonb");
        });

        modelBuilder.Entity<LiveSnapshot>(snapshot =>
        {
            snapshot.ToTable("snapshots", RealtimeSchema).HasKey(s => s.Feed);
            snapshot.Property(s => s.Outcomes).HasColumnType("jsonb");
        });
        modelBuilder.Entity<LiveTripDelay>().ToTable("trip_delays", RealtimeSchema)
            .HasKey(t => new { t.Feed, t.TripId, t.ServiceDate });
        modelBuilder.Entity<LiveVehicle>(vehicle =>
        {
            vehicle.ToTable("vehicle_positions_latest", RealtimeSchema).HasKey(v => v.VehicleId);
            vehicle.Property(v => v.Position).HasColumnType("geometry(Point,4326)");
            vehicle.HasIndex(v => v.Position).HasMethod("gist");
        });

        modelBuilder.Entity<LiveServiceAlerts>(alerts =>
        {
            alerts.ToTable("service_alerts", RealtimeSchema).HasKey(a => a.Id);
            alerts.Property(a => a.Id).ValueGeneratedNever();
            alerts.Property(a => a.Alerts).HasColumnType("jsonb");
        });

        modelBuilder.Entity<RouteDelayHistory>().ToTable("delay_history", RealtimeSchema)
            .HasKey(h => new { h.PeriodStart, h.RouteId });

        // snake_case columns, so hand-written SQL doesn't need quoting
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
        {
            property.SetColumnName(WordStart().Replace(property.Name, "_$0").ToLowerInvariant());
        }
    }

    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex WordStart();
}
