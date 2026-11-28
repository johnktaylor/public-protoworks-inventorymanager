using System.Text;
using InventoryManager.Core.Domain;

namespace InventoryManager.Web;

/// <summary>
/// Reads passwords safely without accepting secrets as command-line arguments.
/// Supports masked interactive console prompts (with confirmation) or a single
/// bounded line from standard input when <c>--password-stdin</c> is passed.
/// </summary>
internal static class ConsolePasswordReader
{
    public static async Task<string> ReadNewPasswordAsync(
        bool fromStdIn,
        TextReader input,
        TextWriter promptWriter,
        bool isInputRedirected,
        Func<string>? interactiveReadLine = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (fromStdIn)
        {
            return await ReadBoundedLineAsync(input, cancellationToken);
        }

        if (isInputRedirected && interactiveReadLine is null)
        {
            throw new InvalidOperationException(
                "Standard input is redirected. Pass --password-stdin to supply a password from stdin.");
        }

        Func<string> readSecret = interactiveReadLine
            ?? (() => ReadMaskedConsoleLine(promptWriter, cancellationToken));

        await promptWriter.WriteAsync("Password (12 to 256 characters): ".AsMemory(), cancellationToken);
        await promptWriter.FlushAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        string password = readSecret();

        await promptWriter.WriteAsync("Confirm password: ".AsMemory(), cancellationToken);
        await promptWriter.FlushAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        string confirmation = readSecret();

        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Passwords do not match.");
        }

        return password;
    }

    private static async Task<string> ReadBoundedLineAsync(
        TextReader input,
        CancellationToken cancellationToken)
    {
        StringBuilder buffer = new();
        char[] single = new char[1];
        bool sawAnyChar = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = await input.ReadAsync(single.AsMemory(), cancellationToken);

            if (read == 0)
            {
                break;
            }

            sawAnyChar = true;
            char ch = single[0];

            if (ch is '\r' or '\n')
            {
                break;
            }

            if (buffer.Length >= PasswordRules.MaxLength)
            {
                throw new InventoryRuleException(
                    $"Password must be at most {PasswordRules.MaxLength} characters.");
            }

            buffer.Append(ch);
        }

        if (!sawAnyChar)
        {
            throw new InvalidOperationException("No password was provided on standard input.");
        }

        // Never trim whitespace: PasswordRules treats spaces as part of the secret.
        return buffer.ToString();
    }

    private static string ReadMaskedConsoleLine(
        TextWriter promptWriter,
        CancellationToken cancellationToken)
    {
        StringBuilder buffer = new();
        bool previousTreatControlCAsInput = false;
        bool changedTreatControlCAsInput = false;

        try
        {
            previousTreatControlCAsInput = Console.TreatControlCAsInput;
            Console.TreatControlCAsInput = true;
            changedTreatControlCAsInput = true;
        }
        catch (Exception exception) when (exception is IOException or PlatformNotSupportedException)
        {
            // No interactive console attached or platform does not support changing the mode.
        }

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                cancellationToken.ThrowIfCancellationRequested();

                if (key.Key == ConsoleKey.Escape ||
                    (key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0))
                {
                    promptWriter.WriteLine();
                    throw new OperationCanceledException(cancellationToken);
                }

                if (key.Key == ConsoleKey.Enter)
                {
                    promptWriter.WriteLine();
                    return buffer.ToString();
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                    }

                    continue;
                }

                // Cap at MaxLength + 1 so memory stays bounded while PasswordRules
                // still sees and rejects overlong input rather than truncating silently.
                if (key.KeyChar != '\0' &&
                    !char.IsControl(key.KeyChar) &&
                    buffer.Length <= PasswordRules.MaxLength)
                {
                    buffer.Append(key.KeyChar);
                }
            }
        }
        finally
        {
            if (changedTreatControlCAsInput)
            {
                try
                {
                    Console.TreatControlCAsInput = previousTreatControlCAsInput;
                }
                catch (Exception exception) when (exception is IOException or PlatformNotSupportedException)
                {
                    // Console handle was detached while reading.
                }
            }
        }
    }
}
