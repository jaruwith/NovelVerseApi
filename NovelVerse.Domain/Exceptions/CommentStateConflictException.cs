namespace NovelVerse.Domain.Exceptions;

public sealed class CommentStateConflictException : Exception
{
    public CommentStateConflictException(string message) : base(message)
    {
    }
}
