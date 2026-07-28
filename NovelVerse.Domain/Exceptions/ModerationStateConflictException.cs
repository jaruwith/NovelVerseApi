namespace NovelVerse.Domain.Exceptions;

public sealed class ModerationStateConflictException(string message) : Exception(message);
