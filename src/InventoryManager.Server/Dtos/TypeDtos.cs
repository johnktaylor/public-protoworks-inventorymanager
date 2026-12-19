using InventoryManager.Core.Domain;

namespace InventoryManager.Server.Dtos;

/// <summary>Body of <c>GET /api/types</c>.</summary>
internal sealed record TypesDto(
    IReadOnlyList<ItemTypeDto> ItemTypes,
    IReadOnlyList<ContainerTypeDto> ContainerTypes,
    IReadOnlyList<ProfileDto> Profiles,
    string DefaultProfileKey,
    bool VirtualGroupingEnabled,
    ItemSortField ItemSortField = ItemSortField.Name,
    SortDirection ItemSortDirection = SortDirection.Ascending);

internal sealed record ProfileDto(
    string Key,
    string Name,
    string Description,
    int DisplayOrder,
    bool IsBuiltIn);

internal sealed record ItemTypeDto(
    Guid Id,
    string Name,
    ItemKind Kind,
    bool IsBuiltIn,
    string? IconKey,
    IReadOnlyList<FieldDefinitionDto> Fields,
    IReadOnlyList<string> ProfileKeys);

internal sealed record ContainerTypeDto(
    Guid Id,
    string Name,
    bool IsBuiltIn,
    string? IconKey,
    IReadOnlyList<FieldDefinitionDto> Fields,
    IReadOnlyList<string> ProfileKeys);

internal sealed record FieldDefinitionDto(
    Guid Id,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText);

/// <summary>Body of <c>PUT /api/database/profile</c>.</summary>
internal sealed record UpdateDefaultProfileRequest(string? ProfileKey);

/// <summary>Response body of <c>PUT /api/database/profile</c>.</summary>
internal sealed record DatabaseProfileDto(string DefaultProfileKey);

/// <summary>Body of <c>PUT /api/database/virtual-grouping</c>.</summary>
internal sealed record UpdateVirtualGroupingRequest(bool? Enabled);

/// <summary>Response body of <c>PUT /api/database/virtual-grouping</c>.</summary>
internal sealed record DatabaseVirtualGroupingDto(bool VirtualGroupingEnabled);

/// <summary>Body of <c>PUT /api/database/item-sort</c>.</summary>
internal sealed record UpdateDatabaseItemSortRequest(ItemSortField? Field, SortDirection? Direction);

/// <summary>Response body of <c>PUT /api/database/item-sort</c>.</summary>
internal sealed record DatabaseItemSortDto(ItemSortField ItemSortField, SortDirection ItemSortDirection);
