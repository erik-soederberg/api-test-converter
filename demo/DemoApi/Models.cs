using System.Text.Json.Serialization;

namespace DemoApi;

public class User
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Role { get; set; }
}

public class Ticket
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public int AssigneeId { get; set; }
}

public class Comment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public int AuthorId { get; set; }
    public required string Text { get; set; }
    public DateTime CreatedAt { get; set; }
}

public static class TicketStatus
{
    public const string Open = "Open";
    public const string InProgress = "InProgress";
    public const string Closed = "Closed";

    public static readonly string[] All = [Open, InProgress, Closed];
}

public sealed record CreateTicketRequest(string Title, int AssigneeId);

public sealed record UpdateStatusRequest(string Status);

public sealed record CreateCommentRequest(int AuthorId, string Text);

public sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
