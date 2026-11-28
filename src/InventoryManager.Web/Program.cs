using System.Runtime.InteropServices;

namespace InventoryManager.Web;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using CancellationTokenSource shutdown = new();
        int shutdownRequested = 0;

        bool TryRequestShutdown()
        {
            if (Interlocked.Exchange(ref shutdownRequested, 1) != 0)
            {
                return false;
            }

            try
            {
                shutdown.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already exiting.
            }

            return true;
        }

        using PosixSignalRegistration? sigTerm = TryRegisterPosixSignal(PosixSignal.SIGTERM, TryRequestShutdown);
        using PosixSignalRegistration? sigInt = TryRegisterPosixSignal(PosixSignal.SIGINT, TryRequestShutdown);

        ConsoleCancelEventHandler? cancelHandler = null;
        if (sigInt is null)
        {
            cancelHandler = (_, eventArgs) =>
            {
                if (TryRequestShutdown())
                {
                    eventArgs.Cancel = true;
                }
            };

            Console.CancelKeyPress += cancelHandler;
        }

        try
        {
            return await WebHostRunner.RunAsync(
                args,
                Console.In,
                Console.Out,
                Console.Error,
                Console.IsInputRedirected,
                cancellationToken: shutdown.Token);
        }
        finally
        {
            if (cancelHandler is not null)
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }
    }

    private static PosixSignalRegistration? TryRegisterPosixSignal(
        PosixSignal signal,
        Func<bool> onSignal)
    {
        try
        {
            return PosixSignalRegistration.Create(signal, context =>
            {
                if (onSignal())
                {
                    context.Cancel = true;
                }
            });
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }
}
