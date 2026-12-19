import type {
  AttachmentMetadataDto,
  ContainerChildrenViewDto,
  ContainerChoiceDto,
  ContainerPathNodeDto,
  ContainerTypeDto,
  CurrentUserDto,
  FieldDefinitionDto,
  FieldValueViewDto,
  ItemTypeDto,
  NodeDetailsDto,
  NodeSummaryDto,
  ProfileDto,
  TypeCatalogDto,
  VirtualItemGroupDto,
} from "../../api/types";

/**
 * Stable ids shared by the fixtures. They look like GUIDs because the wire
 * contract uses GUID strings, but nothing in the browser validates the format.
 */
export const ids = {
  user: "0a0a0a0a-0a0a-4a0a-8a0a-0a0a0a0a0a0a",
  root: "00000000-0000-4000-8000-000000000001",
  home: "11111111-1111-4111-8111-111111111111",
  kitchen: "22222222-2222-4222-8222-222222222222",
  pantry: "33333333-3333-4333-8333-333333333333",
  garage: "44444444-4444-4444-8444-444444444444",
  unallocated: "00000000-0000-4000-8000-000000000002",
  beans: "55555555-5555-4555-8555-555555555555",
  torch: "66666666-6666-4666-8666-666666666666",
  note: "77777777-7777-4777-8777-777777777777",
  shoppingList: "88888888-8888-4888-8888-888888888888",
  attachment: "99999999-9999-4999-8999-999999999999",
  householdType: "aaaa0000-0000-4000-8000-00000000000a",
  unallocatedType: "aaaa0000-0000-4000-8000-00000000000b",
  boxType: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
  shelfType: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
  foodType: "cccccccc-cccc-4ccc-8ccc-cccccccccccc",
  equipmentType: "dddddddd-dddd-4ddd-8ddd-dddddddddddd",
  noteType: "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee",
  listType: "ffffffff-ffff-4fff-8fff-ffffffffffff",
  attachmentType: "12121212-1212-4212-8212-121212121212",
  labelField: "13131313-1313-4313-8313-131313131313",
  volumeField: "14141414-1414-4414-8414-141414141414",
  containerNotesField: "15151515-1515-4515-8515-151515151515",
  brandField: "16161616-1616-4616-8616-161616161616",
  weightField: "17171717-1717-4717-8717-171717171717",
  itemNotesField: "18181818-1818-4818-8818-181818181818",
  resistorsType: "19191919-1919-4919-8919-191919191919",
  esdBagType: "20202020-2020-4020-8020-202020202020",
  customItemType: "21212121-2121-4121-8121-212121212121",
  customContainerType: "22222222-2222-4222-8222-222222222221",
} as const;

export function currentUser(overrides: Partial<CurrentUserDto> = {}): CurrentUserDto {
  return { id: ids.user, userName: "steward", ...overrides };
}

export function fieldDefinition(
  overrides: Partial<FieldDefinitionDto> & Pick<FieldDefinitionDto, "id" | "name">,
): FieldDefinitionDto {
  return {
    fieldType: "String",
    isRequired: false,
    displayOrder: 0,
    helpText: null,
    ...overrides,
  };
}

export function itemType(
  overrides: Partial<ItemTypeDto> & Pick<ItemTypeDto, "id" | "name">,
): ItemTypeDto {
  return {
    kind: "Food",
    isBuiltIn: true,
    iconKey: null,
    fields: [],
    ...overrides,
  };
}

export function containerType(
  overrides: Partial<ContainerTypeDto> & Pick<ContainerTypeDto, "id" | "name">,
): ContainerTypeDto {
  return {
    isBuiltIn: true,
    iconKey: null,
    fields: [],
    ...overrides,
  };
}

export function labelField(): FieldDefinitionDto {
  return fieldDefinition({
    id: ids.labelField,
    name: "Label",
    isRequired: true,
    displayOrder: 0,
  });
}

export function volumeField(): FieldDefinitionDto {
  return fieldDefinition({
    id: ids.volumeField,
    name: "Volume",
    fieldType: "Number",
    displayOrder: 1,
    helpText: "Internal volume in litres.",
  });
}

export function containerNotesField(): FieldDefinitionDto {
  return fieldDefinition({
    id: ids.containerNotesField,
    name: "Notes",
    fieldType: "Text",
    displayOrder: 2,
  });
}

export function brandField(): FieldDefinitionDto {
  return fieldDefinition({ id: ids.brandField, name: "Brand", displayOrder: 0 });
}

export function weightField(): FieldDefinitionDto {
  return fieldDefinition({
    id: ids.weightField,
    name: "Net weight",
    fieldType: "Number",
    displayOrder: 1,
  });
}

export function itemNotesField(): FieldDefinitionDto {
  return fieldDefinition({
    id: ids.itemNotesField,
    name: "Notes",
    fieldType: "Text",
    displayOrder: 2,
  });
}

export function boxType(): ContainerTypeDto {
  return containerType({
    id: ids.boxType,
    name: "Box",
    fields: [labelField(), volumeField(), containerNotesField()],
  });
}

export function shelfType(): ContainerTypeDto {
  return containerType({ id: ids.shelfType, name: "Shelf" });
}

export function profile(
  overrides: Partial<ProfileDto> & Pick<ProfileDto, "key" | "name">,
): ProfileDto {
  return {
    description: `${overrides.name} profile.`,
    displayOrder: 0,
    isBuiltIn: true,
    ...overrides,
  };
}

export function defaultProfiles(): ProfileDto[] {
  return [
    profile({
      key: "emergency-preparation",
      name: "Emergency Preparation",
      displayOrder: 0,
    }),
    profile({
      key: "electronics-workshop",
      name: "Electronics Workshop Storeroom",
      displayOrder: 1,
    }),
  ];
}

export function profiledTypeCatalog(overrides: Partial<TypeCatalogDto> = {}): TypeCatalogDto {
  return {
    profiles: defaultProfiles(),
    defaultProfileKey: "emergency-preparation",
    virtualGroupingEnabled: false,
    itemSortField: "Name",
    itemSortDirection: "Ascending",
    itemTypes: [
      itemType({
        id: ids.foodType,
        name: "Canned Food",
        kind: "Food",
        fields: [brandField(), weightField(), itemNotesField()],
        profileKeys: ["emergency-preparation"],
      }),
      itemType({
        id: ids.equipmentType,
        name: "Lighting",
        kind: "Equipment",
        profileKeys: ["emergency-preparation"],
      }),
      itemType({
        id: ids.resistorsType,
        name: "Resistors",
        kind: "Equipment",
        iconKey: "resistor",
        profileKeys: ["electronics-workshop"],
      }),
      itemType({
        id: ids.customItemType,
        name: "Custom Tool",
        kind: "Equipment",
        isBuiltIn: false,
        profileKeys: [],
      }),
      itemType({ id: ids.noteType, name: "Note", kind: "Note", profileKeys: [] }),
      itemType({ id: ids.listType, name: "List", kind: "List", profileKeys: [] }),
      itemType({ id: ids.attachmentType, name: "Attachment", kind: "Attachment", profileKeys: [] }),
    ],
    containerTypes: [
      containerType({
        id: ids.boxType,
        name: "Box",
        fields: [labelField(), volumeField(), containerNotesField()],
        profileKeys: ["emergency-preparation", "electronics-workshop"],
      }),
      containerType({
        id: ids.shelfType,
        name: "Shelf",
        profileKeys: ["emergency-preparation"],
      }),
      containerType({
        id: ids.esdBagType,
        name: "Electrostatic Bag (ESD)",
        iconKey: "esd-bag",
        profileKeys: ["electronics-workshop"],
      }),
      containerType({
        id: ids.customContainerType,
        name: "Custom Locker",
        isBuiltIn: false,
        profileKeys: [],
      }),
    ],
    ...overrides,
  };
}

export function typeCatalog(overrides: Partial<TypeCatalogDto> = {}): TypeCatalogDto {
  return {
    itemSortField: "Name",
    itemSortDirection: "Ascending",
    itemTypes: [
      itemType({
        id: ids.foodType,
        name: "Canned Food",
        kind: "Food",
        fields: [brandField(), weightField(), itemNotesField()],
      }),
      itemType({ id: ids.equipmentType, name: "Lighting", kind: "Equipment" }),
      itemType({ id: ids.noteType, name: "Note", kind: "Note" }),
      itemType({ id: ids.listType, name: "List", kind: "List" }),
      itemType({ id: ids.attachmentType, name: "Attachment", kind: "Attachment" }),
    ],
    containerTypes: [boxType(), shelfType()],
    ...overrides,
  };
}

function containerChoice(
  overrides: Partial<ContainerChoiceDto> = {},
): ContainerChoiceDto {
  return {
    id: ids.kitchen,
    name: "Kitchen",
    parentContainerId: ids.home,
    typeName: "Box",
    isSystem: false,
    path: "Home / Kitchen",
    depth: 2,
    canEdit: true,
    canMove: true,
    canDelete: true,
    canDuplicate: true,
    virtualGroupingMode: "Inherit",
    itemSortField: "Inherit",
    itemSortDirection: "Inherit",
    ...overrides,
  };
}

/** The picker list the server returns: Root is omitted, paths are sorted. */
export function defaultContainers(): ContainerChoiceDto[] {
  return [
    containerChoice({
      id: ids.home,
      name: "Home",
      parentContainerId: ids.root,
      typeName: "Household",
      // The server derives IsSystem from the container type; Home uses an
      // ordinary type, so it is editable even though it cannot be moved or
      // deleted (the reserved main container).
      isSystem: false,
      path: "Home",
      depth: 1,
      canEdit: true,
      canMove: false,
      canDelete: false,
      canDuplicate: false,
    }),
    containerChoice({
      id: ids.kitchen,
      name: "Kitchen",
      parentContainerId: ids.home,
      typeName: "Box",
      path: "Home / Kitchen",
      depth: 2,
    }),
    containerChoice({
      id: ids.pantry,
      name: "Pantry",
      parentContainerId: ids.kitchen,
      typeName: "Shelf",
      path: "Home / Kitchen / Pantry",
      depth: 3,
    }),
    containerChoice({
      id: ids.unallocated,
      name: "Unallocated",
      parentContainerId: ids.root,
      typeName: "Unallocated",
      isSystem: true,
      path: "Unallocated",
      depth: 1,
      canEdit: false,
      canMove: false,
      canDelete: false,
      canDuplicate: false,
    }),
  ];
}

function containerPathNode(
  overrides: Partial<ContainerPathNodeDto> & Pick<ContainerPathNodeDto, "id" | "name">,
): ContainerPathNodeDto {
  return {
    typeId: ids.boxType,
    typeName: "Box",
    isSystem: false,
    ...overrides,
  };
}

/** Breadcrumb chains below Root, including the container itself. */
export function defaultPaths(): Record<string, ContainerPathNodeDto[]> {
  const home = containerPathNode({
    id: ids.home,
    name: "Home",
    typeId: ids.householdType,
    typeName: "Household",
    isSystem: false,
  });
  const kitchen = containerPathNode({ id: ids.kitchen, name: "Kitchen" });
  const pantry = containerPathNode({
    id: ids.pantry,
    name: "Pantry",
    typeId: ids.shelfType,
    typeName: "Shelf",
  });
  const unallocated = containerPathNode({
    id: ids.unallocated,
    name: "Unallocated",
    typeId: ids.unallocatedType,
    typeName: "Unallocated",
    isSystem: true,
  });

  return {
    [ids.home]: [home],
    [ids.kitchen]: [home, kitchen],
    [ids.pantry]: [home, kitchen, pantry],
    [ids.unallocated]: [unallocated],
  };
}

export function nodeSummary(overrides: Partial<NodeSummaryDto> = {}): NodeSummaryDto {
  return {
    id: ids.kitchen,
    kind: "Container",
    name: "Kitchen",
    typeId: ids.boxType,
    typeName: "Box",
    childCount: 0,
    isSystem: false,
    canEdit: true,
    canMove: true,
    canDelete: true,
    canDuplicate: true,
    quantity: null,
    expiryDate: null,
    maintenanceDate: null,
    parentContainerId: ids.home,
    typeIconKey: null,
    itemKind: null,
    virtualGroupingMode: "Inherit",
    itemSortField: "Inherit",
    itemSortDirection: "Inherit",
    totalItemCount: 0,
    totalItemQuantity: 0,
    ...overrides,
  };
}

export function foodItem(overrides: Partial<NodeSummaryDto> = {}): NodeSummaryDto {
  return nodeSummary({
    id: ids.beans,
    kind: "Item",
    name: "Beans",
    typeId: ids.foodType,
    typeName: "Canned Food",
    quantity: 4,
    expiryDate: "2027-01-31",
    maintenanceDate: null,
    parentContainerId: ids.home,
    itemKind: "Food",
    ...overrides,
  });
}

export function attachmentItem(overrides: Partial<NodeSummaryDto> = {}): NodeSummaryDto {
  return nodeSummary({
    id: ids.attachment,
    kind: "Item",
    name: "Backup.pdf",
    typeId: ids.attachmentType,
    typeName: "Attachment",
    quantity: null,
    expiryDate: null,
    maintenanceDate: null,
    parentContainerId: ids.home,
    itemKind: "Attachment",
    ...overrides,
  });
}

export function noteItem(overrides: Partial<NodeSummaryDto> = {}): NodeSummaryDto {
  return nodeSummary({
    id: ids.note,
    kind: "Item",
    name: "Gate code",
    typeId: ids.noteType,
    typeName: "Note",
    quantity: null,
    expiryDate: null,
    maintenanceDate: null,
    parentContainerId: ids.home,
    itemKind: "Note",
    ...overrides,
  });
}

export function listItem(overrides: Partial<NodeSummaryDto> = {}): NodeSummaryDto {
  return nodeSummary({
    id: ids.shoppingList,
    kind: "Item",
    name: "Shopping",
    typeId: ids.listType,
    typeName: "List",
    quantity: null,
    expiryDate: null,
    maintenanceDate: null,
    parentContainerId: ids.home,
    itemKind: "List",
    ...overrides,
  });
}

export function nodeDetails(overrides: Partial<NodeDetailsDto> = {}): NodeDetailsDto {
  return {
    ...nodeSummary(),
    createdAt: "2026-01-01T00:00:00.000Z",
    updatedAt: "2026-02-01T12:00:00.000Z",
    fieldValues: [],
    noteText: null,
    listEntries: null,
    attachment: null,
    ...overrides,
  };
}

export function fieldValueView(
  definition: FieldDefinitionDto,
  value: { numberValue?: number | null; textValue?: string | null },
): FieldValueViewDto {
  return {
    fieldDefinitionId: definition.id,
    name: definition.name,
    fieldType: definition.fieldType,
    isRequired: definition.isRequired,
    ...value,
  };
}

export function attachmentMetadata(
  overrides: Partial<AttachmentMetadataDto> = {},
): AttachmentMetadataDto {
  return {
    fileName: "backup.pdf",
    contentType: "application/pdf",
    length: 2048,
    sha256: "a3f1c2d4e5b6a7f8091a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f70",
    createdAt: "2026-03-04T09:30:00.000Z",
    ...overrides,
  };
}

export function virtualItemGroup(
  overrides: Partial<VirtualItemGroupDto> = {},
): VirtualItemGroupDto {
  return {
    groupKey: "group-key-1",
    containerId: ids.home,
    name: "Beans",
    itemTypeId: ids.foodType,
    typeName: "Canned Food",
    typeIconKey: null,
    itemKind: "Food",
    totalQuantity: 4,
    minimumQuantity: 0,
    expiryDate: null,
    maintenanceDate: null,
    fieldValues: [],
    members: [],
    ...overrides,
  };
}

export function childrenView(
  overrides: Partial<ContainerChildrenViewDto> = {},
): ContainerChildrenViewDto {
  return {
    containerId: ids.home,
    globalVirtualGroupingEnabled: false,
    containerVirtualGroupingMode: "Inherit",
    effectiveVirtualGroupingEnabled: false,
    globalItemSortField: "Name",
    globalItemSortDirection: "Ascending",
    containerItemSortField: "Inherit",
    containerItemSortDirection: "Inherit",
    effectiveItemSortField: "Name",
    effectiveItemSortDirection: "Ascending",
    containers: [],
    items: [],
    ungroupedItems: [],
    virtualGroups: [],
    totalItemCount: 0,
    totalItemQuantity: 0,
    ...overrides,
  };
}
