using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Serializes tests that bind a real Kestrel port or temporarily move the
/// test output's wwwroot. They are slower and share process-wide resources, so
/// running them in parallel would make the assertions racy.
/// </summary>
[CollectionDefinition("Server tests", DisableParallelization = true)]
public sealed class ServerTestCollection;
