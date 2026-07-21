namespace NovelVerse.Domain.Exceptions;

public sealed class StoryStateConflictException(string message) : Exception(message);
