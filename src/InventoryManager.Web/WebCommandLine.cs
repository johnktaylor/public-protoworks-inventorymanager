using System.Globalization;
using System.Net;
using InventoryManager.Core.Models;
using InventoryManager.Server;

namespace InventoryManager.Web;

/// <summary>
/// Minimal argument handling for the standalone web server and user CLI. Kept
/// dependency-free to match <c>InventoryManager.Mcp</c>.
/// </summary>
internal static class WebCommandLine
{
    public const string HelpText =
        """
        Inventory Manager standalone web server

        Usage:
          InventoryManager.Web [serve] [options]
          InventoryManager.Web users list [--database <path>]
          InventoryManager.Web users add <username> [--database <path>] [--password-stdin]
          InventoryManager.Web users rename <old-username> <new-username> [--database <path>]
          InventoryManager.Web users reset-password <username> [--database <path>] [--password-stdin]
          InventoryManager.Web users delete <username> [--database <path>]

        Serve options:
          --database <path>            Inventory Manager database to serve. When omitted,
                                       the last database opened by the desktop app is used.
          --bind <ip>                  IP address to listen on (default: 127.0.0.1).
                                       Use 0.0.0.0 to listen on all IPv4 interfaces.
          --port <1-65535>             TCP port to listen on (default: 5180).
          --https                      Serve HTTPS using the PFX certificate from --cert.
          --cert <path>                Path to a PFX certificate file (requires --https).
                                       Password is read from INVENTORYMANAGER_CERT_PASSWORD.
          --trust-proxy [ip|cidr|...]  Trust X-Forwarded-For and X-Forwarded-Proto headers
                                       from a reverse proxy. With no value, trusts loopback
                                       (127.0.0.1 and ::1). Repeat or comma-separate to add
                                       explicit proxy IPs, CIDR ranges, or 'loopback'.
          --trust-proxy-hops <1-10>    Maximum trusted proxy hops (default: 1; requires
                                       --trust-proxy).
          --help, -h                   Show this help and exit.

        User management options:
          --database <path>            Inventory Manager database to update.
          --password-stdin             Read the password from standard input (one line)
                                       instead of prompting interactively.
        """;

    public static WebCommandLineOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return new WebCommandLineOptions(WebCommandKind.Serve, BindAddress: IPAddress.Loopback);
        }

        if (args[0] is "--help" or "-h")
        {
            return new WebCommandLineOptions(WebCommandKind.Help);
        }

        if (string.Equals(args[0], "users", StringComparison.OrdinalIgnoreCase))
        {
            return ParseUsersCommand(args);
        }

        int startIndex = string.Equals(args[0], "serve", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        return ParseServeCommand(args, startIndex);
    }

    private static WebCommandLineOptions ParseServeCommand(IReadOnlyList<string> args, int startIndex)
    {
        string? databasePath = null;
        IPAddress bindAddress = IPAddress.Loopback;
        int port = ServerSettings.DefaultPort;
        bool useHttps = false;
        string? certificatePath = null;
        bool trustProxyFlag = false;
        List<string> proxyEntries = [];
        int? forwardLimit = null;

        for (int index = startIndex; index < args.Count; index++)
        {
            string argument = args[index];

            if (argument is "--help" or "-h")
            {
                return new WebCommandLineOptions(WebCommandKind.Help);
            }

            if (TryReadOptionValue(args, ref index, "--database", out string? dbValue))
            {
                databasePath = ValidateOptionValue("--database", dbValue);
                continue;
            }

            if (TryReadOptionValue(args, ref index, "--bind", out string? bindValue))
            {
                bindAddress = ParseBindAddress(ValidateOptionValue("--bind", bindValue));
                continue;
            }

            if (TryReadOptionValue(args, ref index, "--port", out string? portValue))
            {
                port = ParsePort(ValidateOptionValue("--port", portValue));
                continue;
            }

            if (argument == "--https")
            {
                useHttps = true;
                continue;
            }

            if (TryReadOptionValue(args, ref index, "--cert", out string? certValue))
            {
                certificatePath = ValidateOptionValue("--cert", certValue);
                continue;
            }

            if (argument == "--trust-proxy")
            {
                trustProxyFlag = true;

                // Optional value: consume the next argument only when it does
                // not look like another flag.
                if (index + 1 < args.Count && !args[index + 1].StartsWith('-'))
                {
                    proxyEntries.Add(args[++index]);
                }
                else
                {
                    proxyEntries.Add("loopback");
                }

                continue;
            }

            const string trustProxyPrefix = "--trust-proxy=";
            if (argument.StartsWith(trustProxyPrefix, StringComparison.Ordinal))
            {
                string value = argument[trustProxyPrefix.Length..];
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException(
                        "--trust-proxy= requires a value, or pass --trust-proxy without '=' to trust loopback.");
                }

                trustProxyFlag = true;
                proxyEntries.Add(value);
                continue;
            }

            if (TryReadOptionValue(args, ref index, "--trust-proxy-hops", out string? hopsValue))
            {
                forwardLimit = ParseForwardLimit(ValidateOptionValue("--trust-proxy-hops", hopsValue));
                continue;
            }

            throw new ArgumentException($"Unknown argument '{argument}'. Use --help for usage.");
        }

        if (useHttps && certificatePath is null)
        {
            throw new ArgumentException("--https requires --cert <path>.");
        }

        if (!useHttps && certificatePath is not null)
        {
            throw new ArgumentException("--cert requires --https.");
        }

        if (forwardLimit.HasValue && !trustProxyFlag)
        {
            throw new ArgumentException("--trust-proxy-hops requires --trust-proxy.");
        }

        ProxyTrustOptions? proxyTrust = trustProxyFlag
            ? ProxyTrustOptions.Parse(proxyEntries, forwardLimit ?? ProxyTrustOptions.DefaultForwardLimit)
            : null;

        return new WebCommandLineOptions(
            WebCommandKind.Serve,
            DatabasePath: databasePath is null ? null : Path.GetFullPath(databasePath),
            BindAddress: bindAddress,
            Port: port,
            UseHttps: useHttps,
            CertificatePath: certificatePath is null ? null : Path.GetFullPath(certificatePath),
            ProxyTrust: proxyTrust);
    }

    private static WebCommandLineOptions ParseUsersCommand(IReadOnlyList<string> args)
    {
        if (args.Count < 2 || args[1] is "--help" or "-h")
        {
            return new WebCommandLineOptions(WebCommandKind.Help);
        }

        string subcommand = args[1];
        WebCommandKind kind = subcommand.ToLowerInvariant() switch
        {
            "list" => WebCommandKind.UsersList,
            "add" => WebCommandKind.UsersAdd,
            "rename" => WebCommandKind.UsersRename,
            "reset-password" => WebCommandKind.UsersResetPassword,
            "delete" => WebCommandKind.UsersDelete,
            _ => throw new ArgumentException(
                $"Unknown users subcommand '{subcommand}'. Use --help for usage."),
        };

        string? databasePath = null;
        bool passwordFromStdIn = false;
        List<string> positional = [];

        for (int index = 2; index < args.Count; index++)
        {
            string argument = args[index];

            if (argument is "--help" or "-h")
            {
                return new WebCommandLineOptions(WebCommandKind.Help);
            }

            if (TryReadOptionValue(args, ref index, "--database", out string? dbValue))
            {
                databasePath = ValidateOptionValue("--database", dbValue);
                continue;
            }

            if (argument == "--password-stdin")
            {
                if (kind is not (WebCommandKind.UsersAdd or WebCommandKind.UsersResetPassword))
                {
                    throw new ArgumentException(
                        $"--password-stdin is only supported for 'users add' and 'users reset-password'.");
                }

                passwordFromStdIn = true;
                continue;
            }

            if (argument.StartsWith('-'))
            {
                throw new ArgumentException($"Unknown argument '{argument}'. Use --help for usage.");
            }

            positional.Add(argument);
        }

        string? fullDatabasePath = databasePath is null ? null : Path.GetFullPath(databasePath);

        switch (kind)
        {
            case WebCommandKind.UsersList:
                ExpectPositionalCount(positional, 0, "users list");
                return new WebCommandLineOptions(kind, DatabasePath: fullDatabasePath);

            case WebCommandKind.UsersAdd:
                ExpectPositionalCount(positional, 1, "users add <username>");
                return new WebCommandLineOptions(
                    kind,
                    DatabasePath: fullDatabasePath,
                    UserName: positional[0],
                    PasswordFromStdIn: passwordFromStdIn);

            case WebCommandKind.UsersRename:
                ExpectPositionalCount(positional, 2, "users rename <old-username> <new-username>");
                return new WebCommandLineOptions(
                    kind,
                    DatabasePath: fullDatabasePath,
                    UserName: positional[0],
                    NewUserName: positional[1]);

            case WebCommandKind.UsersResetPassword:
                ExpectPositionalCount(positional, 1, "users reset-password <username>");
                return new WebCommandLineOptions(
                    kind,
                    DatabasePath: fullDatabasePath,
                    UserName: positional[0],
                    PasswordFromStdIn: passwordFromStdIn);

            case WebCommandKind.UsersDelete:
                ExpectPositionalCount(positional, 1, "users delete <username>");
                return new WebCommandLineOptions(
                    kind,
                    DatabasePath: fullDatabasePath,
                    UserName: positional[0]);

            default:
                throw new InvalidOperationException($"Unsupported users command '{kind}'.");
        }
    }

    private static void ExpectPositionalCount(List<string> positional, int expected, string usage)
    {
        if (positional.Count != expected)
        {
            throw new ArgumentException($"Invalid arguments. Usage: InventoryManager.Web {usage}");
        }
    }

    private static bool TryReadOptionValue(
        IReadOnlyList<string> args,
        ref int index,
        string optionName,
        out string? value)
    {
        string argument = args[index];

        if (argument == optionName)
        {
            if (index + 1 >= args.Count)
            {
                throw new ArgumentException($"{optionName} requires a value.");
            }

            value = args[++index];
            return true;
        }

        string prefix = optionName + "=";
        if (argument.StartsWith(prefix, StringComparison.Ordinal))
        {
            value = argument[prefix.Length..];
            return true;
        }

        value = null;
        return false;
    }

    private static string ValidateOptionValue(string optionName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{optionName} requires a value.");
        }

        if (value.StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"{optionName} requires a value. The next argument looks like another option.");
        }

        return value;
    }

    private static IPAddress ParseBindAddress(string value)
    {
        if (!IPAddress.TryParse(value, out IPAddress? address))
        {
            throw new ArgumentException(
                $"Invalid --bind address '{value}'. Provide an IP address such as 127.0.0.1 or 0.0.0.0.");
        }

        return address;
    }

    private static int ParsePort(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1 or > 65535)
        {
            throw new ArgumentException(
                $"Invalid --port '{value}'. Port must be a whole number from 1 to 65535.");
        }

        return port;
    }

    private static int ParseForwardLimit(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int hops) ||
            hops is < ProxyTrustOptions.MinForwardLimit or > ProxyTrustOptions.MaxForwardLimit)
        {
            throw new ArgumentException(
                $"Invalid --trust-proxy-hops '{value}'. Value must be between {ProxyTrustOptions.MinForwardLimit} and {ProxyTrustOptions.MaxForwardLimit}.");
        }

        return hops;
    }
}
