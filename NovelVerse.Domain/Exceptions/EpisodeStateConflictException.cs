namespace NovelVerse.Domain.Exceptions;

public sealed class EpisodeStateConflictException(string message) : Exception(message);
