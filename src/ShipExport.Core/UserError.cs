namespace ShipExport.Core;

/// <summary>Something the user can fix: the message says what is wrong and what to do. It is shown without a stack trace.</summary>
public sealed class UserError(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Whether this comes from a file or folder that can't be used, and not from a fault of the program.</summary>
    public static bool IsExpected(Exception e) => e is UserError or IOException or UnauthorizedAccessException or InvalidDataException;
}
