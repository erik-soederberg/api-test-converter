using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DemoApi;

public class DemoDbContext(DbContextOptions<DemoDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Comment> Comments => Set<Comment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // SQLite loses DateTimeKind; mark all dates as UTC so JSON ends with "Z".
        var utc = new ValueConverter<DateTime, DateTime>(
            v => v,
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        modelBuilder.Entity<Ticket>(e =>
        {
            e.Property(t => t.CreatedAt).HasConversion(utc);
            e.HasOne<User>().WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Comment>(e =>
        {
            e.Property(c => c.CreatedAt).HasConversion(utc);
            e.HasOne<Ticket>().WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });

        SeedData.Apply(modelBuilder);
    }
}

/// <summary>
/// Mock data. Must match demo/collections/DIFFICULTIES.md exactly; the Postman tests depend on it.
/// </summary>
public static class SeedData
{
    public static void Apply(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>().HasData(
            new User { Id = 1, Name = "Anna Lund", Role = "Admin" },
            new User { Id = 2, Name = "Lina Berg", Role = "Technician" },
            new User { Id = 3, Name = "Omar Haddad", Role = "Technician" },
            new User { Id = 4, Name = "Sara Nilsson", Role = "Technician" },
            new User { Id = 5, Name = "Johan Ek", Role = "Requester" },
            new User { Id = 6, Name = "Maria Svensson", Role = "Requester" },
            new User { Id = 7, Name = "Ali Karimi", Role = "Requester" },
            new User { Id = 8, Name = "Eva Holm", Role = "Manager" });

        modelBuilder.Entity<Ticket>().HasData(
            new Ticket { Id = 1, Title = "Printer on floor 3 is jammed", Status = TicketStatus.Open, CreatedAt = Utc(2026, 11, 2, 8, 15), AssigneeId = 2 },
            new Ticket { Id = 2, Title = "VPN drops every hour", Status = TicketStatus.Open, CreatedAt = Utc(2026, 11, 5, 13, 40), AssigneeId = 3 },
            new Ticket { Id = 3, Title = "New laptop for Johan", Status = TicketStatus.Closed, CreatedAt = Utc(2026, 10, 20, 9, 0), AssigneeId = 4 },
            new Ticket { Id = 4, Title = "Projector in room B12 has no signal", Status = TicketStatus.Open, CreatedAt = Utc(2026, 11, 10, 7, 30), AssigneeId = 2 },
            new Ticket { Id = 5, Title = "Reset password for Maria", Status = TicketStatus.Closed, CreatedAt = Utc(2026, 10, 28, 15, 5), AssigneeId = 3 },
            new Ticket { Id = 6, Title = "Teams camera not detected", Status = TicketStatus.InProgress, CreatedAt = Utc(2026, 11, 12, 10, 20), AssigneeId = 4 });

        modelBuilder.Entity<Comment>().HasData(
            new Comment { Id = 1, TicketId = 1, AuthorId = 5, Text = "The printer shows error E04.", CreatedAt = Utc(2026, 11, 2, 8, 20) },
            new Comment { Id = 2, TicketId = 1, AuthorId = 2, Text = "Ordered a new fuser unit.", CreatedAt = Utc(2026, 11, 2, 10, 5) },
            new Comment { Id = 3, TicketId = 2, AuthorId = 6, Text = "Happens on both Wi-Fi and cable.", CreatedAt = Utc(2026, 11, 5, 14, 0) });
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
