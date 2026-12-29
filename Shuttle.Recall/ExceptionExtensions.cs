using Shuttle.Contract;

namespace Shuttle.Recall;

internal static class ExceptionExtensions
{
    extension(Exception ex)
    {
        internal string AllMessages()
        {
            var messages = new List<string>();

            for (var exception = Guard.AgainstNull(ex); exception != null; exception = exception.InnerException)
            {
                messages.Add(exception.Message);
            }

            return string.Join(" / ", messages);
        }
    }
}
