namespace NovelVerse.Application.Common.Exceptions;

public sealed class ForbiddenException : Exception
{
    public ForbiddenException(string message = "Access is forbidden.") : base(message)
    {
    }
}
