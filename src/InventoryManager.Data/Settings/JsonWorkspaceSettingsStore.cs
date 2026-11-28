using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;

namespace InventoryManager.Data.Settings;

/// <summary>
/// Stores the last opened path, recent list, and theme as JSON under the local
/// application data folder. Settings never live in an inventory database.
/// </summary>
public sealed class JsonWorkspaceSettingsStore : IWorkspaceSettingsStore
{
    private static readonly JsonSerializerOptions _serializerOptions = CreateSerializerOptions();

    private readonly string _settingsPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Set when an existing settings file could not be read. Saves are then
    /// refused so a corrupt or unreadable file is never silently overwritten.
    /// Cleared when a later load succeeds or the file is missing.
    /// </summary>
    private bool _loadFailed;

    public JsonWorkspaceSettingsStore()
        : this(Infrastructure.InventoryManagerPaths.SettingsPath)
    {
    }

    /// <summary>Used by tests to keep settings out of the real user profile.</summary>
    public JsonWorkspaceSettingsStore(string settingsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        _settingsPath = Path.GetFullPath(settingsPath);
    }

    public async Task<WorkspaceSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(WorkspaceSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await SaveCoreAsync(settings, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            WorkspaceSettings current = await LoadCoreAsync(cancellationToken);
            await SaveCoreAsync(current with { Theme = theme }, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            WorkspaceSettings current = await LoadCoreAsync(cancellationToken);
            await SaveCoreAsync(
                current with
                {
                    TreeZoom = ZoomRules.Normalize(treeZoom),
                    DetailZoom = ZoomRules.Normalize(detailZoom),
                },
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            WorkspaceSettings current = await LoadCoreAsync(cancellationToken);
            await SaveCoreAsync(
                current with { Server = ServerSettings.Normalize(server) },
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<WorkspaceSettings> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_settingsPath))
        {
            // A missing file is the normal first run, not an error.
            _loadFailed = false;
            return WorkspaceSettings.Empty;
        }

        try
        {
            await using FileStream stream = new(
                _settingsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);

            WorkspaceSettingsFile? file =
                await JsonSerializer.DeserializeAsync<WorkspaceSettingsFile>(
                    stream,
                    _serializerOptions,
                    cancellationToken);

            if (file is null)
            {
                throw new WorkspaceSettingsException();
            }

            _loadFailed = false;

            return new WorkspaceSettings(
                file.LastDatabasePath,
                file.RecentDatabases ?? [],
                file.Theme ?? ThemePreference.System,
                ZoomRules.NormalizePersisted(file.TreeZoom),
                ZoomRules.NormalizePersisted(file.DetailZoom))
            {
                Server = ServerSettings.Normalize(file.Server),
            };
        }
        catch (JsonException)
        {
            // The file exists but is not readable settings. Keep it intact and
            // report the problem; the caller can show an actionable message.
            _loadFailed = true;
            throw new WorkspaceSettingsException();
        }
        catch (IOException)
        {
            _loadFailed = true;
            throw new WorkspaceSettingsException();
        }
        catch (UnauthorizedAccessException)
        {
            _loadFailed = true;
            throw new WorkspaceSettingsException();
        }
    }

    private async Task SaveCoreAsync(WorkspaceSettings settings, CancellationToken cancellationToken)
    {
        if (_loadFailed)
        {
            // Never replace a file that the user may still want to inspect or
            // recover. A later successful load clears the flag.
            throw new WorkspaceSettingsException();
        }

        string? directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = _settingsPath + ".tmp";
        WorkspaceSettingsFile file = new(
            settings.LastDatabasePath,
            settings.RecentDatabases.ToList(),
            settings.Theme,
            ZoomRules.Normalize(settings.TreeZoom),
            ZoomRules.Normalize(settings.DetailZoom),
            ServerSettings.Normalize(settings.Server));

        try
        {
            await using (FileStream stream = new(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, file, _serializerOptions, cancellationToken);
            }

            File.Move(temporaryPath, _settingsPath, overwrite: true);
        }
        catch
        {
            // A failed write must not leave a partial temporary file behind.
            // The real settings file is still intact because it is only replaced
            // after the temporary write succeeds.
            TryDeleteTemporaryFile(temporaryPath);
            throw;
        }
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The caller still sees the original write failure; a leftover
            // temporary file is harmless and is overwritten next time.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
        };

        options.Converters.Add(new TolerantThemePreferenceConverter());
        options.Converters.Add(new TolerantZoomConverter());
        options.Converters.Add(new TolerantServerSettingsConverter());
        return options;
    }

    private sealed record WorkspaceSettingsFile(
        string? LastDatabasePath,
        List<string>? RecentDatabases,
        ThemePreference? Theme,
        double? TreeZoom,
        double? DetailZoom,
        ServerSettings? Server);

    /// <summary>
    /// Reads a zoom member as a number or numeric string. Any other token is
    /// skipped and treated as missing, so one bad zoom value cannot discard the
    /// last path, the recent list, or the theme. Missing or skipped values are
    /// normalized to 100% by <see cref="ZoomRules.NormalizePersisted"/>.
    /// </summary>
    private sealed class TolerantZoomConverter : JsonConverter<double?>
    {
        public override double? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType == JsonTokenType.Number)
            {
                return reader.TryGetDouble(out double number) ? number : null;
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? text = reader.GetString();

                return double.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double parsed)
                    ? parsed
                    : null;
            }

            reader.Skip();
            return null;
        }

        public override void Write(
            Utf8JsonWriter writer,
            double? value,
            JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteNumberValue(value.Value);
        }
    }

    /// <summary>
    /// Reads valid enum strings and ignores an unknown persisted theme instead
    /// of rejecting the whole settings file and losing the last path/recent list.
    /// </summary>
    private sealed class TolerantThemePreferenceConverter : JsonConverter<ThemePreference?>
    {
        public override ThemePreference? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? text = reader.GetString();

                if (Enum.TryParse(text, ignoreCase: true, out ThemePreference parsed) &&
                    Enum.IsDefined(typeof(ThemePreference), parsed))
                {
                    return parsed;
                }

                return ThemePreference.System;
            }

            if (reader.TokenType == JsonTokenType.Number)
            {
                return reader.TryGetInt32(out int numeric) &&
                       Enum.IsDefined(typeof(ThemePreference), numeric)
                    ? (ThemePreference)numeric
                    : ThemePreference.System;
            }

            reader.Skip();
            return ThemePreference.System;
        }

        public override void Write(
            Utf8JsonWriter writer,
            ThemePreference? value,
            JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStringValue(value.Value.ToString());
        }
    }

    /// <summary>
    /// Reads the server block field by field so one malformed member cannot
    /// discard the last database path, the recent list, or the theme. Missing
    /// members fall back to the documented defaults.
    /// </summary>
    private sealed class TolerantServerSettingsConverter : JsonConverter<ServerSettings?>
    {
        public override ServerSettings? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                return null;
            }

            bool enabled = false;
            string bindAddress = ServerSettings.LoopbackAddress;
            int port = ServerSettings.DefaultPort;
            bool useHttps = false;
            string? certificatePath = null;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    reader.Skip();
                    continue;
                }

                string propertyName = reader.GetString() ?? string.Empty;
                reader.Read();

                switch (propertyName.ToLowerInvariant())
                {
                    case "enabled":
                        enabled = ReadBoolean(ref reader);
                        break;
                    case "bindaddress":
                        bindAddress = ReadString(ref reader) ?? ServerSettings.LoopbackAddress;
                        break;
                    case "port":
                        port = ReadInt32(ref reader) ?? ServerSettings.DefaultPort;
                        break;
                    case "usehttps":
                        useHttps = ReadBoolean(ref reader);
                        break;
                    case "certificatepath":
                        certificatePath = ReadString(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return ServerSettings.Normalize(
                new ServerSettings(enabled, bindAddress, port, useHttps, certificatePath));
        }

        public override void Write(
            Utf8JsonWriter writer,
            ServerSettings? value,
            JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            ServerSettings settings = ServerSettings.Normalize(value);
            writer.WriteStartObject();
            writer.WriteBoolean("enabled", settings.Enabled);
            writer.WriteString("bindAddress", settings.BindAddress);
            writer.WriteNumber("port", settings.Port);
            writer.WriteBoolean("useHttps", settings.UseHttps);
            writer.WriteString("certificatePath", settings.CertificatePath);
            writer.WriteEndObject();
        }

        private static bool ReadBoolean(ref Utf8JsonReader reader)
        {
            if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
            {
                return reader.GetBoolean();
            }

            reader.Skip();
            return false;
        }

        private static string? ReadString(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                return reader.GetString();
            }

            reader.Skip();
            return null;
        }

        private static int? ReadInt32(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int value))
            {
                return value;
            }

            reader.Skip();
            return null;
        }
    }
}
