namespace Core.Data.Entities;

public sealed class AuditEvent
{
    public long Id { get; set; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Origin { get; init; }
    public required string Message { get; init; }
}
