using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Serializes headless Avalonia tests. The headless platform installs a single
/// static application and dispatcher; two tests sharing it at once can close the
/// window or drain the dispatcher while the other is still running.
/// </summary>
[CollectionDefinition("Headless UI tests", DisableParallelization = true)]
public sealed class HeadlessTestCollection;
