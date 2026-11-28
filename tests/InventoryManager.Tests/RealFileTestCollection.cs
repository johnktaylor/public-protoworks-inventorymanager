using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Serializes tests that use real file-system watchers and real SQLite files so
/// they cannot interfere with one another's debounce timers, WAL checkpoints, or
/// file locks. These tests are slow and stateful; running them in parallel makes
/// their timing assertions flaky.
/// </summary>
[CollectionDefinition("Real file tests", DisableParallelization = true)]
public sealed class RealFileTestCollection;
