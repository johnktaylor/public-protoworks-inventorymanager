using System.Reflection;

namespace InventoryManager.Core.Models;

/// <summary>
/// Resolves the reported application version from an assembly, preferring
/// <see cref="AssemblyInformationalVersionAttribute"/> (without any build
/// metadata suffix after <c>+</c>) and falling back to the 3-part numeric
/// assembly version.
/// </summary>
public static class AppVersionReader
{
    public static string GetVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        string? informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        return FormatVersion(informational, assembly.GetName().Version);
    }

    public static string FormatVersion(string? informationalVersion, Version? assemblyVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            int plusIndex = informationalVersion.IndexOf('+');
            string trimmed = (plusIndex >= 0
                ? informationalVersion[..plusIndex]
                : informationalVersion).Trim();

            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return assemblyVersion?.ToString(3) ?? "0.0.0";
    }
}
