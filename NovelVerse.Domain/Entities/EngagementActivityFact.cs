using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class EngagementActivityFact
{
    private EngagementActivityFact() { IdempotencyKey = CanonicalRequestHash = string.Empty; }
    public EngagementActivityFact(Guid id, Guid sessionId, int sequence, string idempotencyKey,
        string hash, EngagementActivityType type, int seconds, decimal progress,
        bool qualifiedTransition, bool completionTransition, DateTimeOffset now)
    {
        Id = id; SessionId = sessionId; Sequence = sequence; IdempotencyKey = idempotencyKey;
        CanonicalRequestHash = hash; ActivityType = type; AcceptedActiveSeconds = seconds;
        AcceptedProgress = progress; QualifiedTransition = qualifiedTransition;
        CompletionTransition = completionTransition; ServerAcceptedAt = CreatedAt = now;
    }
    public Guid Id { get; private set; }
    public Guid SessionId { get; private set; }
    public int Sequence { get; private set; }
    public string IdempotencyKey { get; private set; }
    public string CanonicalRequestHash { get; private set; }
    public EngagementActivityType ActivityType { get; private set; }
    public int AcceptedActiveSeconds { get; private set; }
    public decimal AcceptedProgress { get; private set; }
    public bool QualifiedTransition { get; private set; }
    public bool CompletionTransition { get; private set; }
    public DateTimeOffset ServerAcceptedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
