/**
 * Wire types for the Inventory Manager web API.
 *
 * These mirror the server contract exactly: camelCase members, lower-case GUID
 * strings, `yyyy-MM-dd` dates, and RFC 7807 problem details for errors. Do not
 * add members here without a matching server change, because the server rejects
 * unknown JSON members.
 */

export type ItemKind = "Food" | "Equipment" | "Note" | "List" | "Attachment";

export type FieldType = "Number" | "String" | "Text";

export type NodeKind = "Container" | "Item";

export type DeleteContainerMode = "cascade" | "reparent";

export interface CurrentUserDto {
  id: string;
  userName: string;
}

export interface LoginRequest {
  userName: string;
  password: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface FieldDefinitionDto {
  id: string;
  name: string;
  fieldType: FieldType;
  isRequired: boolean;
  displayOrder: number;
  helpText: string | null;
}

export interface ProfileDto {
  key: string;
  name: string;
  description: string;
  displayOrder: number;
  isBuiltIn: boolean;
}

export interface UpdateDefaultProfileDto {
  profileKey: string;
}

export interface DatabaseProfileDto {
  defaultProfileKey: string;
}

export interface ItemTypeDto {
  id: string;
  name: string;
  kind: ItemKind;
  isBuiltIn: boolean;
  iconKey: string | null;
  fields: FieldDefinitionDto[];
  profileKeys?: string[];
}

export interface ContainerTypeDto {
  id: string;
  name: string;
  isBuiltIn: boolean;
  iconKey: string | null;
  fields: FieldDefinitionDto[];
  profileKeys?: string[];
}

export interface TypeCatalogDto {
  itemTypes: ItemTypeDto[];
  containerTypes: ContainerTypeDto[];
  profiles?: ProfileDto[];
  defaultProfileKey?: string;
}

export interface ContainerChoiceDto {
  id: string;
  name: string;
  parentContainerId: string | null;
  typeName: string;
  isSystem: boolean;
  path: string;
  depth: number;
  canEdit: boolean;
  canMove: boolean;
  canDelete: boolean;
}

export interface NodeSummaryDto {
  id: string;
  kind: NodeKind;
  name: string;
  typeId: string;
  typeName: string;
  childCount: number;
  isSystem: boolean;
  canEdit: boolean;
  canMove: boolean;
  canDelete: boolean;
  quantity?: number | null;
  expiryDate?: string | null;
  maintenanceDate?: string | null;
  parentContainerId?: string | null;
  typeIconKey?: string | null;
  itemKind?: ItemKind | null;
}

export interface FieldValueViewDto {
  fieldDefinitionId: string;
  name: string;
  fieldType: FieldType;
  isRequired: boolean;
  numberValue?: number | null;
  textValue?: string | null;
}

export interface ItemListEntryDto {
  id?: string | null;
  text: string;
  isChecked: boolean;
}

export interface AttachmentMetadataDto {
  fileName: string;
  contentType: string | null;
  length: number;
  sha256: string;
  createdAt: string;
}

export interface NodeDetailsDto extends NodeSummaryDto {
  createdAt: string;
  updatedAt: string;
  fieldValues: FieldValueViewDto[];
  noteText?: string | null;
  listEntries?: ItemListEntryDto[] | null;
  attachment?: AttachmentMetadataDto | null;
}

export interface ContainerPathNodeDto {
  id: string;
  name: string;
  typeId: string;
  typeName: string;
  isSystem: boolean;
}

export interface FieldValueDto {
  fieldDefinitionId: string;
  numberValue?: number | null;
  textValue?: string | null;
}

export interface CreateContainerDto {
  name: string;
  containerTypeId: string;
  parentContainerId?: string | null;
  fieldValues: FieldValueDto[];
}

export interface UpdateContainerDto extends CreateContainerDto {
  confirmTypeChange?: boolean;
  expectedUpdatedAt?: string | null;
}

export interface CreateItemDto {
  name: string;
  itemTypeId: string;
  containerId?: string | null;
  quantity: number;
  expiryDate?: string | null;
  maintenanceDate?: string | null;
  fieldValues: FieldValueDto[];
  noteText?: string | null;
  listEntries?: ItemListEntryDto[] | null;
}

export interface UpdateItemDto {
  name: string;
  itemTypeId: string;
  containerId: string;
  quantity: number;
  expiryDate?: string | null;
  maintenanceDate?: string | null;
  fieldValues: FieldValueDto[];
  confirmTypeChange?: boolean;
  expectedUpdatedAt?: string | null;
  noteText?: string | null;
  listEntries?: ItemListEntryDto[] | null;
}

export interface CreatedIdDto {
  id: string;
}

export interface MoveNodeDto {
  containerId: string;
}

export interface DeleteContainerResultDto {
  deletedContainers: number;
  deletedItems: number;
  reparentedContainers: number;
  reparentedItems: number;
}
