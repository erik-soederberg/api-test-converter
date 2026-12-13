using System.Text;
using DemoApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<DemoDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Demo")));
builder.Services.Configure<DemoCredentials>(builder.Configuration.GetSection("DemoCredentials"));
builder.Services.AddSingleton<TokenStore>();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Fresh database with the same mock data on every start, so test runs are repeatable.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DemoDbContext>();
    db.Database.EnsureDeleted();
    db.Database.EnsureCreated();
}

// Health: no auth, plain text "Healthy".
app.MapHealthChecks("/api/health");

// Auth: Basic credentials in, bearer token out.
app.MapPost("/api/auth/token", (HttpRequest request, IOptions<DemoCredentials> credentials, TokenStore tokens) =>
    credentials.Value.IsValidBasicHeader(request.Headers.Authorization.ToString())
        ? Results.Ok(new TokenResponse(tokens.Issue(), "Bearer", TokenStore.LifetimeSeconds))
        : Results.Unauthorized());

// Tickets and comments: bearer token.
var tickets = app.MapGroup("/api/tickets").AddEndpointFilter<BearerTokenFilter>();

tickets.MapGet("", async (string? status, DemoDbContext db) =>
{
    var query = db.Tickets.AsNoTracking();
    if (!string.IsNullOrEmpty(status))
    {
        query = query.Where(t => t.Status == status);
    }

    return await query.OrderByDescending(t => t.CreatedAt).ToListAsync();
});

tickets.MapPost("", async (CreateTicketRequest request, DemoDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(request.Title) || !await db.Users.AnyAsync(u => u.Id == request.AssigneeId))
    {
        return Results.BadRequest(new { error = "A title and an existing assigneeId are required." });
    }

    var ticket = new Ticket
    {
        Title = request.Title,
        Status = TicketStatus.Open,
        CreatedAt = DateTime.UtcNow,
        AssigneeId = request.AssigneeId,
    };
    db.Tickets.Add(ticket);
    await db.SaveChangesAsync();

    return Results.Created($"/api/tickets/{ticket.Id}", ticket);
});

tickets.MapGet("/{id:int}", async (int id, DemoDbContext db) =>
    await db.Tickets.FindAsync(id) is { } ticket ? Results.Ok(ticket) : Results.NotFound());

tickets.MapPatch("/{id:int}/status", async (int id, UpdateStatusRequest request, DemoDbContext db) =>
{
    if (!TicketStatus.All.Contains(request.Status))
    {
        return Results.BadRequest(new { error = $"Status must be one of: {string.Join(", ", TicketStatus.All)}." });
    }

    if (await db.Tickets.FindAsync(id) is not { } ticket)
    {
        return Results.NotFound();
    }

    ticket.Status = request.Status;
    await db.SaveChangesAsync();
    return Results.Ok(ticket);
});

tickets.MapDelete("/{id:int}", async (int id, DemoDbContext db) =>
{
    if (await db.Tickets.FindAsync(id) is not { } ticket)
    {
        return Results.NotFound();
    }

    db.Tickets.Remove(ticket);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// Plain text with Windows line breaks (\r\n) on purpose: difficulty D5.
tickets.MapGet("/{id:int}/export", async (int id, DemoDbContext db) =>
{
    var row = await db.Tickets
        .Where(t => t.Id == id)
        .Join(db.Users, t => t.AssigneeId, u => u.Id, (t, u) => new { t.Id, t.Title, t.Status, Assignee = u.Name })
        .SingleOrDefaultAsync();

    if (row is null)
    {
        return Results.NotFound();
    }

    var text = $"Ticket {row.Id}\r\nTitle: {row.Title}\r\nStatus: {row.Status}\r\nAssignee: {row.Assignee}\r\n";
    return Results.Text(text, "text/plain", Encoding.UTF8);
});

tickets.MapGet("/{id:int}/comments", async (int id, DemoDbContext db) =>
    await db.Tickets.AnyAsync(t => t.Id == id)
        ? Results.Ok(await db.Comments.AsNoTracking().Where(c => c.TicketId == id).OrderBy(c => c.Id).ToListAsync())
        : Results.NotFound());

tickets.MapPost("/{id:int}/comments", async (int id, CreateCommentRequest request, DemoDbContext db) =>
{
    if (!await db.Tickets.AnyAsync(t => t.Id == id))
    {
        return Results.NotFound();
    }

    if (string.IsNullOrWhiteSpace(request.Text) || !await db.Users.AnyAsync(u => u.Id == request.AuthorId))
    {
        return Results.BadRequest(new { error = "Text and an existing authorId are required." });
    }

    var comment = new Comment
    {
        TicketId = id,
        AuthorId = request.AuthorId,
        Text = request.Text,
        CreatedAt = DateTime.UtcNow,
    };
    db.Comments.Add(comment);
    await db.SaveChangesAsync();

    return Results.Created($"/api/tickets/{id}/comments/{comment.Id}", comment);
});

// Users: API key.
var users = app.MapGroup("/api/users").AddEndpointFilter<ApiKeyFilter>();

users.MapGet("", async (DemoDbContext db) =>
    await db.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync());

users.MapGet("/{id:int}", async (int id, DemoDbContext db) =>
    await db.Users.FindAsync(id) is { } user ? Results.Ok(user) : Results.NotFound());

app.Run();
