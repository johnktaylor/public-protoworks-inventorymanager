using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Core.Reports;
using InventoryManager.Server;
using InventoryManager.Services;
using InventoryManager.ViewModels;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Records every question and answer so tests can assert that the user was
/// asked before a destructive operation.
/// </summary>
public sealed class FakeConfirmationService : IConfirmationService
{
    public Queue<bool> Answers { get; } = new();

    public bool DefaultAnswer { get; set; } = true;

    public bool ThrowOnError { get; set; }

    /// <summary>When set, <see cref="ShowMessageAsync"/> throws it after recording the request.</summary>
    public Exception? MessageFailure { get; set; }

    public List<ConfirmationRequest> Confirmations { get; } = [];

    public List<MessageRequest> Messages { get; } = [];

    public List<MessageRequest> Errors { get; } = [];

    public Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "Continue",
        string cancelText = "Cancel")
    {
        Confirmations.Add(new ConfirmationRequest(title, message, confirmText, cancelText));
        return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : DefaultAnswer);
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add(new MessageRequest(title, message));

        if (MessageFailure is not null)
        {
            return Task.FromException(MessageFailure);
        }

        return Task.CompletedTask;
    }

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add(new MessageRequest(title, message));

        if (ThrowOnError)
        {
            throw new InvalidOperationException("The error dialog failed.");
        }

        return Task.CompletedTask;
    }

    public sealed record ConfirmationRequest(
        string Title,
        string Message,
        string ConfirmText,
        string CancelText);

    public sealed record MessageRequest(string Title, string Message);
}

/// <summary>
/// Stands in for the Avalonia dialog layer. Handlers receive the view model the
/// production shell created, so tests can drive the real editor view models.
/// </summary>
public sealed class FakeDialogService : IDialogService
{
    public Func<ItemEditorViewModel, Task<bool>>? OnShowItemEditor { get; set; }

    public Func<ContainerEditorViewModel, Task<bool>>? OnShowContainerEditor { get; set; }

    public Func<TypeEditorViewModel, Task>? OnShowTypeEditor { get; set; }

    public Func<DeleteContainerViewModel, Task<ContainerDeleteMode?>>? OnShowDeleteContainer { get; set; }

    public Func<ConsumeItemViewModel, Task<double?>>? OnShowConsumeItem { get; set; }

    public Func<AboutViewModel, Task>? OnShowAbout { get; set; }

    public Func<ReportsViewModel, Task>? OnShowReports { get; set; }

    public Func<MovementLogViewModel, Task>? OnShowMovementLog { get; set; }

    public Func<ServerSettingsViewModel, Task>? OnShowServerSettings { get; set; }

    public Func<UsersViewModel, Task>? OnShowUsers { get; set; }

    public Func<ProfileSelectionViewModel, Task<string?>>? OnShowChooseProfile { get; set; }

    public Func<ExportOptionsViewModel, Task<bool?>>? OnShowExportOptions { get; set; }

    public List<ItemEditorViewModel> ItemEditors { get; } = [];

    public List<ContainerEditorViewModel> ContainerEditors { get; } = [];

    public List<TypeEditorViewModel> TypeEditors { get; } = [];

    public List<DeleteContainerViewModel> DeleteDialogs { get; } = [];

    public List<ConsumeItemViewModel> ConsumeDialogs { get; } = [];

    public List<AboutViewModel> Abouts { get; } = [];

    public List<ReportsViewModel> Reports { get; } = [];

    public List<MovementLogViewModel> MovementLogs { get; } = [];

    public List<ServerSettingsViewModel> ServerSettings { get; } = [];

    public List<UsersViewModel> UserDialogs { get; } = [];

    public List<ProfileSelectionViewModel> ProfileDialogs { get; } = [];

    public List<ExportOptionsViewModel> ExportDialogs { get; } = [];

    public Task<bool> ShowItemEditorAsync(ItemEditorViewModel viewModel)
    {
        ItemEditors.Add(viewModel);
        return OnShowItemEditor?.Invoke(viewModel) ?? Task.FromResult(false);
    }

    public Task<bool> ShowContainerEditorAsync(ContainerEditorViewModel viewModel)
    {
        ContainerEditors.Add(viewModel);
        return OnShowContainerEditor?.Invoke(viewModel) ?? Task.FromResult(false);
    }

    public Task ShowTypeEditorAsync(TypeEditorViewModel viewModel)
    {
        TypeEditors.Add(viewModel);
        return OnShowTypeEditor?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task<ContainerDeleteMode?> ShowDeleteContainerAsync(DeleteContainerViewModel viewModel)
    {
        DeleteDialogs.Add(viewModel);
        return OnShowDeleteContainer?.Invoke(viewModel) ?? Task.FromResult<ContainerDeleteMode?>(null);
    }

    public Task<double?> ShowConsumeItemAsync(ConsumeItemViewModel viewModel)
    {
        ConsumeDialogs.Add(viewModel);
        return OnShowConsumeItem?.Invoke(viewModel) ?? Task.FromResult<double?>(null);
    }

    public Task ShowAboutAsync(AboutViewModel viewModel)
    {
        Abouts.Add(viewModel);
        return OnShowAbout?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task ShowReportsAsync(ReportsViewModel viewModel)
    {
        Reports.Add(viewModel);
        return OnShowReports?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task ShowMovementLogAsync(MovementLogViewModel viewModel)
    {
        MovementLogs.Add(viewModel);
        return OnShowMovementLog?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task ShowServerSettingsAsync(ServerSettingsViewModel viewModel)
    {
        ServerSettings.Add(viewModel);
        return OnShowServerSettings?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task ShowUsersAsync(UsersViewModel viewModel)
    {
        UserDialogs.Add(viewModel);
        return OnShowUsers?.Invoke(viewModel) ?? Task.CompletedTask;
    }

    public Task<string?> ShowChooseProfileAsync(ProfileSelectionViewModel viewModel)
    {
        ProfileDialogs.Add(viewModel);
        return OnShowChooseProfile is not null
            ? OnShowChooseProfile(viewModel)
            : Task.FromResult<string?>(viewModel.SelectedProfile?.Key ?? BuiltInTypes.DefaultProfileKey);
    }

    public Task<bool?> ShowExportOptionsAsync(ExportOptionsViewModel viewModel)
    {
        ExportDialogs.Add(viewModel);
        return OnShowExportOptions is not null
            ? OnShowExportOptions(viewModel)
            : Task.FromResult<bool?>(viewModel.IncludeAttachments);
    }
}

/// <summary>Chooses an explicit path or cancels, without opening any window.</summary>
public sealed class FakeFilePickerService : IFilePickerService
{
    public string? OpenDatabasePath { get; set; }

    public string? SaveDatabasePath { get; set; }

    public string? OpenJsonLinesPath { get; set; }

    public string? SaveJsonLinesPath { get; set; }

    public string? ImportDatabasePath { get; set; }

    public string? AttachmentPath { get; set; }

    public string? AttachmentSavePath { get; set; }

    public string? SaveReportPath { get; set; }

    public string? CertificatePath { get; set; }

    public List<string> SuggestedFileNames { get; } = [];

    public Task<string?> PickOpenDatabaseAsync() => Task.FromResult(OpenDatabasePath);

    public Task<string?> PickSaveDatabaseAsync(string suggestedFileName)
    {
        SuggestedFileNames.Add(suggestedFileName);
        return Task.FromResult(SaveDatabasePath);
    }

    public Task<string?> PickOpenJsonLinesAsync() => Task.FromResult(OpenJsonLinesPath);

    public Task<string?> PickSaveJsonLinesAsync(string suggestedFileName)
    {
        SuggestedFileNames.Add(suggestedFileName);
        return Task.FromResult(SaveJsonLinesPath);
    }

    public Task<string?> PickOpenDatabaseForImportAsync() => Task.FromResult(ImportDatabasePath);

    public Task<string?> PickAttachmentAsync() => Task.FromResult(AttachmentPath);

    public Task<string?> PickAttachmentSaveTargetAsync(string suggestedFileName)
    {
        SuggestedFileNames.Add(suggestedFileName);
        return Task.FromResult(AttachmentSavePath);
    }

    public Exception? SaveReportFailure { get; set; }

    /// <summary>Completes when the report save picker has been shown.</summary>
    public TaskCompletionSource<bool> SaveReportStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, the report save picker waits here until the test releases it.</summary>
    public TaskCompletionSource<bool>? SaveReportGate { get; set; }

    public async Task<string?> PickSaveReportAsync(string suggestedFileName)
    {
        SuggestedFileNames.Add(suggestedFileName);
        SaveReportStarted.TrySetResult(true);

        if (SaveReportGate is { } gate)
        {
            await gate.Task;
        }

        if (SaveReportFailure is not null)
        {
            throw SaveReportFailure;
        }

        return SaveReportPath;
    }

    public Task<string?> PickCertificateAsync() => Task.FromResult(CertificatePath);
}

/// <summary>Records PDF exports and can be configured to fail like the real exporter.</summary>
public sealed class FakeReportPdfExporter : IReportPdfExporter
{
    public List<ExportCall> Exports { get; } = [];

    public Exception? Failure { get; set; }

    /// <summary>Completes when an export has started and is waiting at <see cref="Gate"/>.</summary>
    public TaskCompletionSource<bool> Started { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, the export waits here until the test releases it.</summary>
    public TaskCompletionSource<bool>? Gate { get; set; }

    public async Task ExportAsync(
        InventoryReport report,
        string destinationPath,
        string? activeDatabasePath,
        IReadOnlyList<string> knownDatabasePaths,
        CancellationToken cancellationToken = default)
    {
        // Match the real exporter, which never writes a document for a token
        // that was cancelled before the export started (for example while the
        // save picker was open and the window closed).
        cancellationToken.ThrowIfCancellationRequested();

        Exports.Add(new ExportCall(
            report,
            destinationPath,
            activeDatabasePath,
            knownDatabasePaths.ToList()));

        Started.TrySetResult(true);

        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }
    }

    public sealed record ExportCall(
        InventoryReport Report,
        string DestinationPath,
        string? ActiveDatabasePath,
        IReadOnlyList<string> KnownDatabasePaths);
}

/// <summary>
/// Builds scripted reports and records every request. A request can be held at a
/// gate, so tests can prove a newer reload wins and that busy state is not
/// cleared by a superseded load.
/// </summary>
public sealed class FakeInventoryReportService : IInventoryReportService
{
    private readonly Queue<TaskCompletionSource<bool>> _gates = new();

    public List<Request> Requests { get; } = [];

    public Func<ReportKind, Guid?, InventoryReport>? BuildReport { get; set; }

    public Exception? Failure { get; set; }

    /// <summary>Completes when the first request has been recorded.</summary>
    public TaskCompletionSource<bool> Started { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Queues one gate; the next request waits on it until released.</summary>
    public TaskCompletionSource<bool> EnqueueGate()
    {
        TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _gates.Enqueue(gate);
        return gate;
    }

    public async Task<InventoryReport> BuildAsync(
        ReportKind kind,
        Guid? containerId,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new Request(kind, containerId));
        Started.TrySetResult(true);

        if (_gates.Count > 0)
        {
            await _gates.Dequeue().Task.WaitAsync(cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        return BuildReport?.Invoke(kind, containerId)
            ?? ReportData.Create(kind);
    }

    public sealed record Request(ReportKind Kind, Guid? ContainerId);
}

/// <summary>
/// Delegates to the real inventory service but holds
/// <see cref="UpdateContainerAsync"/> at a gate, so a test can observe the editor
/// while a save is genuinely in flight.
/// </summary>
public sealed class GatedInventoryService : IInventoryService
{
    private readonly IInventoryService _inner;
    private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatedInventoryService(IInventoryService inner)
    {
        _inner = inner;
    }

    /// <summary>Completes when an update has started and is waiting at the gate.</summary>
    public Task Started => _started.Task;

    public void Release() => _gate.TrySetResult(true);

    public async Task UpdateContainerAsync(
        UpdateContainerRequest request,
        CancellationToken cancellationToken = default)
    {
        _started.TrySetResult(true);
        await _gate.Task.WaitAsync(cancellationToken);
        await _inner.UpdateContainerAsync(request, cancellationToken);
    }

    public Task<Guid> CreateContainerAsync(
        CreateContainerRequest request,
        CancellationToken cancellationToken = default) =>
        _inner.CreateContainerAsync(request, cancellationToken);

    public Task<Guid> CreateItemAsync(
        CreateItemRequest request,
        CancellationToken cancellationToken = default) =>
        _inner.CreateItemAsync(request, cancellationToken);

    public Task UpdateItemAsync(
        UpdateItemRequest request,
        CancellationToken cancellationToken = default) =>
        _inner.UpdateItemAsync(request, cancellationToken);

    public Task MoveContainerAsync(
        Guid containerId,
        Guid newParentContainerId,
        CancellationToken cancellationToken = default) =>
        _inner.MoveContainerAsync(containerId, newParentContainerId, cancellationToken);

    public Task MoveItemAsync(
        Guid itemId,
        Guid newContainerId,
        CancellationToken cancellationToken = default) =>
        _inner.MoveItemAsync(itemId, newContainerId, cancellationToken);

    public Task<DeleteContainerResult> DeleteContainerAsync(
        Guid containerId,
        ContainerDeleteMode mode,
        CancellationToken cancellationToken = default) =>
        _inner.DeleteContainerAsync(containerId, mode, cancellationToken);

    public Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default) =>
        _inner.DeleteItemAsync(itemId, cancellationToken);

    public Task<ConsumeItemResult> ConsumeItemAsync(
        Guid itemId,
        double quantityConsumed,
        CancellationToken cancellationToken = default) =>
        _inner.ConsumeItemAsync(itemId, quantityConsumed, cancellationToken);

    public Task<Guid> DuplicateContainerAsync(
        Guid containerId,
        string? newName = null,
        CancellationToken cancellationToken = default) =>
        _inner.DuplicateContainerAsync(containerId, newName, cancellationToken);

    public Task<Guid> DuplicateItemAsync(
        Guid itemId,
        string? newName = null,
        CancellationToken cancellationToken = default) =>
        _inner.DuplicateItemAsync(itemId, newName, cancellationToken);
}

/// <summary>Records the legacy-data migration call without touching the file system.</summary>
public sealed class FakeApplicationDataMigrator : IApplicationDataMigrator
{
    public bool Called { get; private set; }

    public Exception? Failure { get; set; }

    public Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        Called = true;
        return Failure is null
            ? Task.CompletedTask
            : Task.FromException(Failure);
    }
}

/// <summary>Records theme application without touching Avalonia.</summary>
public sealed class FakeThemeService : IThemeService
{
    public List<ThemePreference> Applied { get; } = [];

    public ThemePreference? LastApplied => Applied.Count == 0 ? null : Applied[^1];

    public void Apply(ThemePreference preference) => Applied.Add(preference);
}

/// <summary>Runs posted work inline, so monitor tests need no UI thread.</summary>
public sealed class SynchronousUserInterfaceDispatcher : IUserInterfaceDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}

/// <summary>
/// Records observation start/stop and write brackets, and lets a test raise a
/// change event synchronously instead of waiting for FileSystemWatcher timing.
/// </summary>
public sealed class FakeDatabaseChangeMonitor : IDatabaseChangeMonitor
{
    public event EventHandler? Changed;

    public List<string> StartedPaths { get; } = [];

    public int StopCount { get; private set; }

    public int LocalWriteCount { get; private set; }

    public int BeginWriteCount { get; private set; }

    /// <summary>When set, <see cref="Start"/> throws it to simulate a watcher failure.</summary>
    public Exception? StartFailure { get; set; }

    public string? LastStartedPath => StartedPaths.Count == 0 ? null : StartedPaths[^1];

    public void Start(string databasePath)
    {
        if (StartFailure is not null)
        {
            throw StartFailure;
        }

        StartedPaths.Add(databasePath);
    }

    public void Stop() => StopCount++;

    public void BeginLocalWrite() => BeginWriteCount++;

    public void EndLocalWrite() => LocalWriteCount++;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
    }
}

/// <summary>
/// Delegates to the real workspace but reports a test-owned default path, so a
/// view-model test never creates or opens the user's real inventory database.
/// </summary>
public sealed class TestWorkspace : IInventoryWorkspace
{
    private readonly IInventoryWorkspace _inner;

    public TestWorkspace(IInventoryWorkspace inner, string defaultDatabasePath)
    {
        _inner = inner;
        DefaultDatabasePath = defaultDatabasePath;
    }

    public string DefaultDatabasePath { get; }

    /// <summary>When set, <see cref="GetSettingsAsync"/> returns this instead of the inner store.</summary>
    public WorkspaceSettings? SettingsOverride { get; set; }

    public string? CurrentDatabasePath => _inner.CurrentDatabasePath;

    public string GetDefaultDatabasePath() => DefaultDatabasePath;

    public Task<WorkspaceSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        SettingsOverride is null
            ? _inner.GetSettingsAsync(cancellationToken)
            : Task.FromResult(SettingsOverride);

    public Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(
        CancellationToken cancellationToken = default) =>
        _inner.GetAppliedMigrationsAsync(cancellationToken);

    public Task OpenAsync(
        string databasePath,
        CancellationToken cancellationToken = default,
        bool remember = true,
        bool readOnly = false) =>
        _inner.OpenAsync(databasePath, cancellationToken, remember, readOnly);

    public Task CreateAsync(string databasePath, CancellationToken cancellationToken = default) =>
        _inner.CreateAsync(databasePath, cancellationToken);

    public Task CreateAsync(
        string databasePath,
        string? defaultProfileKey,
        CancellationToken cancellationToken = default) =>
        _inner.CreateAsync(databasePath, defaultProfileKey, cancellationToken);

    public Task CloseAsync() => _inner.CloseAsync();

    public List<ThemePreference> SavedThemes { get; } = [];

    public Exception? SaveThemeFailure { get; set; }

    public TaskCompletionSource<ThemePreference> ThemeSaved { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task SaveThemeAsync(
        ThemePreference theme,
        CancellationToken cancellationToken = default)
    {
        if (SaveThemeFailure is not null)
        {
            throw SaveThemeFailure;
        }

        await _inner.SaveThemeAsync(theme, cancellationToken);
        SavedThemes.Add(theme);
        ThemeSaved.TrySetResult(theme);
    }

    public List<(double TreeZoom, double DetailZoom)> SavedZooms { get; } = [];

    public Exception? SaveZoomFailure { get; set; }

    public TaskCompletionSource<(double TreeZoom, double DetailZoom)> ZoomSaved { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default)
    {
        if (SaveZoomFailure is not null)
        {
            throw SaveZoomFailure;
        }

        await _inner.SaveZoomAsync(treeZoom, detailZoom, cancellationToken);
        SavedZooms.Add((treeZoom, detailZoom));
        ZoomSaved.TrySetResult((treeZoom, detailZoom));
    }

    public List<ServerSettings> SavedServers { get; } = [];

    public Exception? SaveServerFailure { get; set; }

    public async Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default)
    {
        if (SaveServerFailure is not null)
        {
            throw SaveServerFailure;
        }

        await _inner.SaveServerAsync(server, cancellationToken);
        SavedServers.Add(server);
    }
}

/// <summary>Records which users had their live web sessions invalidated.</summary>
public sealed class FakeWebSessionInvalidator : IWebSessionInvalidator
{
    public List<Guid> InvalidatedUsers { get; } = [];

    public void InvalidateUser(Guid userId) => InvalidatedUsers.Add(userId);
}

/// <summary>Export fake that records its target and reports a fixed record count.</summary>
public sealed class FakeExportService : IInventoryExportService
{
    public string? LastDestinationPath { get; private set; }

    public IReadOnlyList<string>? LastKnownDatabasePaths { get; private set; }

    public bool? LastIncludeAttachments { get; private set; }

    public bool? LastOverwrite { get; private set; }

    public int CallCount { get; private set; }

    public int RecordCount { get; set; } = 7;

    public Exception? Failure { get; set; }

    public Task<ExportResult> ExportJsonLinesAsync(
        string destinationPath,
        IReadOnlyList<string>? knownDatabasePaths = null,
        bool includeAttachments = false,
        bool overwrite = true,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        LastDestinationPath = destinationPath;
        LastIncludeAttachments = includeAttachments;
        LastOverwrite = overwrite;
        LastKnownDatabasePaths = knownDatabasePaths;

        if (Failure is not null)
        {
            return Task.FromException<ExportResult>(Failure);
        }

        return Task.FromResult(new ExportResult(RecordCount));
    }
}

/// <summary>Import fake that records the source and can return a scripted result.</summary>
public sealed class FakeImportService : IInventoryImportService
{
    public string? LastJsonLinesPath { get; private set; }

    public string? LastDatabasePath { get; private set; }

    public ImportResult Result { get; set; } = new(1, 2, 3, 4, 5, 6);

    public Exception? Failure { get; set; }

    public Task<ImportResult> ImportJsonLinesAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        LastJsonLinesPath = sourcePath;

        return Failure is not null
            ? Task.FromException<ImportResult>(Failure)
            : Task.FromResult(Result);
    }

    public Task<ImportResult> ImportDatabaseAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        LastDatabasePath = sourcePath;

        return Failure is not null
            ? Task.FromException<ImportResult>(Failure)
            : Task.FromResult(Result);
    }
}

/// <summary>
/// Stands in for the attachment store so editor tests can assert the exact
/// container, name, and bytes each command passes, without writing a database.
/// </summary>
public sealed class FakeItemAttachmentService : IItemAttachmentService
{
    public List<ItemAttachmentView> Stored { get; } = [];

    public List<AddCall> Adds { get; } = [];

    public List<Guid> Deletes { get; } = [];

    public List<Guid> ListCalls { get; } = [];

    public List<Guid> OpenCalls { get; } = [];

    public List<ReplaceCall> Replaces { get; } = [];

    public Dictionary<Guid, byte[]> Contents { get; } = [];

    public Exception? AddFailure { get; set; }

    public Exception? ReplaceFailure { get; set; }

    public Exception? DeleteFailure { get; set; }

    public Exception? ListFailure { get; set; }

    /// <summary>Runs inside <see cref="OpenReadAsync"/>, so a test can change the world mid-copy.</summary>
    public Action? OnOpenRead { get; set; }

    public Task<IReadOnlyList<ItemAttachmentView>> ListAsync(
        Guid containerId,
        CancellationToken cancellationToken = default)
    {
        ListCalls.Add(containerId);

        if (ListFailure is not null)
        {
            return Task.FromException<IReadOnlyList<ItemAttachmentView>>(ListFailure);
        }

        return Task.FromResult<IReadOnlyList<ItemAttachmentView>>(
            Stored.Where(attachment => attachment.ContainerId == containerId).ToList());
    }

    public async Task<ItemAttachmentView> AddAsync(
        Guid containerId,
        string fileName,
        string? contentType,
        Stream content,
        string? itemName = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        CancellationToken cancellationToken = default)
    {
        if (AddFailure is not null)
        {
            throw AddFailure;
        }

        using MemoryStream buffer = new();
        await content.CopyToAsync(buffer, cancellationToken);
        byte[] bytes = buffer.ToArray();

        ItemAttachmentView attachment = new(
            Guid.NewGuid(),
            containerId,
            ItemContentRules.NormalizeAttachmentFileName(fileName),
            ItemContentRules.NormalizeContentType(contentType),
            bytes.Length,
            ItemContentRules.ComputeSha256(bytes),
            DateTimeOffset.UnixEpoch);

        Adds.Add(new AddCall(containerId, fileName, contentType, bytes, itemName, fieldValues));
        Stored.Add(attachment);
        Contents[attachment.Id] = bytes;
        return attachment;
    }

    public async Task<ItemAttachmentView> ReplaceAsync(
        Guid itemId,
        string itemName,
        string fileName,
        string? contentType,
        Stream content,
        DateTimeOffset? expectedUpdatedAt = null,
        IReadOnlyList<FieldValueInput>? fieldValues = null,
        Guid? newContainerId = null,
        CancellationToken cancellationToken = default)
    {
        if (ReplaceFailure is not null)
        {
            throw ReplaceFailure;
        }

        using MemoryStream buffer = new();
        await content.CopyToAsync(buffer, cancellationToken);
        byte[] bytes = buffer.ToArray();

        int index = Stored.FindIndex(attachment => attachment.Id == itemId);

        if (index < 0)
        {
            throw new InventoryRuleException("The attachment was not found.");
        }

        ItemAttachmentView replacement = Stored[index] with
        {
            ContainerId = newContainerId ?? Stored[index].ContainerId,
            FileName = ItemContentRules.NormalizeAttachmentFileName(fileName),
            ContentType = ItemContentRules.NormalizeContentType(contentType),
            Length = bytes.Length,
            Sha256 = ItemContentRules.ComputeSha256(bytes),
        };

        Stored[index] = replacement;
        Contents[itemId] = bytes;
        Replaces.Add(new ReplaceCall(
            itemId,
            itemName,
            fileName,
            contentType,
            bytes,
            expectedUpdatedAt,
            fieldValues,
            newContainerId));
        return replacement;
    }

    public Task<ItemAttachmentView?> GetAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Stored.FirstOrDefault(attachment => attachment.Id == attachmentId));

    public Task<ItemAttachmentContent> OpenReadAsync(
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        OpenCalls.Add(attachmentId);
        OnOpenRead?.Invoke();

        if (!Contents.TryGetValue(attachmentId, out byte[]? bytes))
        {
            throw new InventoryRuleException("The attachment was not found.");
        }

        ItemAttachmentView attachment = Stored.Single(row => row.Id == attachmentId);
        return Task.FromResult(
            new ItemAttachmentContent(attachment, new MemoryStream(bytes, writable: false)));
    }

    public Task DeleteAsync(
        Guid attachmentId,
        DateTimeOffset? expectedUpdatedAt = null,
        CancellationToken cancellationToken = default)
    {
        if (DeleteFailure is not null)
        {
            return Task.FromException(DeleteFailure);
        }

        Deletes.Add(attachmentId);
        Stored.RemoveAll(attachment => attachment.Id == attachmentId);
        Contents.Remove(attachmentId);
        return Task.CompletedTask;
    }

    public sealed record AddCall(
        Guid ContainerId,
        string FileName,
        string? ContentType,
        byte[] Content,
        string? ItemName = null,
        IReadOnlyList<FieldValueInput>? FieldValues = null);

    public sealed record ReplaceCall(
        Guid ItemId,
        string ItemName,
        string FileName,
        string? ContentType,
        byte[] Content,
        DateTimeOffset? ExpectedUpdatedAt = null,
        IReadOnlyList<FieldValueInput>? FieldValues = null,
        Guid? NewContainerId = null);
}
