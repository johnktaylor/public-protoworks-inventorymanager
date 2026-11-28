using Xunit;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Gives every test its own migrated, seeded SQLite database and an explicit
/// clock. xUnit creates a new test-class instance per test, so nothing is
/// shared between tests.
/// </summary>
public abstract class DatabaseTest : IAsyncLifetime
{
    protected TestTimeProvider Clock { get; private set; } = null!;

    protected TestDatabase Db { get; private set; } = null!;

    public virtual async Task InitializeAsync()
    {
        Clock = new TestTimeProvider();
        Db = await TestDatabase.CreateAsync(Clock);
    }

    public virtual async Task DisposeAsync()
    {
        await Db.DisposeAsync();
    }
}

/// <summary>A view-model test with a real temporary database and fake UI services.</summary>
public abstract class ViewModelTest : IAsyncLifetime
{
    protected TestTimeProvider Clock { get; private set; } = null!;

    protected TestApp App { get; private set; } = null!;

    protected TestDatabase Db => App.Database;

    public virtual async Task InitializeAsync()
    {
        Clock = new TestTimeProvider();
        App = await TestApp.CreateAsync(Clock);
    }

    public virtual async Task DisposeAsync()
    {
        await App.DisposeAsync();
    }
}
