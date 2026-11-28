namespace InventoryManager.Mcp;

/// <summary>
/// Minimal argument handling. The host has two flags and one value, so it does
/// not take a command-line parsing dependency just for them.
/// </summary>
internal static class McpCommandLine
{
    public const string HelpText =
        """
        Inventory Manager MCP server (stdio transport)

        Usage:
          InventoryManager.Mcp --database <path> [--read-only]
          InventoryManager.Mcp [--read-only]

        Options:
          --database <path>  Inventory Manager database to serve. When omitted, the
                             last database opened by the desktop app is used.
          --read-only        Reject every mutating tool.
          --help, -h         Show this help on stderr and exit.

        The server speaks MCP over stdin/stdout and writes all logs to stderr.
        """;

    public static McpCommandLineOptions Parse(IReadOnlyList<string> args)
    {
        string? databasePath = null;
        bool readOnly = false;
        bool showHelp = false;

        for (int index = 0; index < args.Count; index++)
        {
            string argument = args[index];

            if (argument is "--help" or "-h")
            {
                showHelp = true;
                continue;
            }

            if (argument == "--read-only")
            {
                readOnly = true;
                continue;
            }

            if (argument == "--database")
            {
                if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                {
                    throw new ArgumentException("--database requires a path.");
                }

                string value = args[++index];
                databasePath = ParseDatabaseValue(value);
                continue;
            }

            const string prefix = "--database=";
            if (argument.StartsWith(prefix, StringComparison.Ordinal))
            {
                databasePath = ParseDatabaseValue(argument[prefix.Length..]);
                continue;
            }

            throw new ArgumentException($"Unknown argument '{argument}'. Use --help for usage.");
        }

        if (databasePath is not null)
        {
            databasePath = Path.GetFullPath(databasePath);
        }

        return new McpCommandLineOptions(databasePath, readOnly, showHelp);
    }

    private static string ParseDatabaseValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("--database requires a path.");
        }

        if (value.StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "--database requires a path. The next argument looks like another option.");
        }

        return value;
    }
}
