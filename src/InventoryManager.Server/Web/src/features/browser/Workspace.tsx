import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import {
  getTypes,
  updateDefaultProfile,
  updateGlobalItemSort,
  updateVirtualGrouping,
} from "../../api/catalogApi";
import { toApiError } from "../../api/client";
import {
  duplicateContainer,
  duplicateItem,
  getContainerChildrenView,
  getContainerPath,
  getContainers,
  updateContainerItemSort,
  updateContainerVirtualGrouping,
} from "../../api/nodesApi";
import type {
  ContainerChildrenViewDto,
  ContainerItemSortField,
  ContainerPathNodeDto,
  ContainerSortDirection,
  ItemSortField,
  NodeSummaryDto,
  SortDirection,
  VirtualGroupingMode,
  VirtualItemGroupDto,
} from "../../api/types";
import { ChangePasswordDialog } from "../../auth/ChangePasswordDialog";
import { useAuth } from "../../auth/useAuth";
import { Breadcrumb } from "../../components/Breadcrumb";
import { ContainerSelect } from "../../components/ContainerSelect";
import { ErrorNotice } from "../../components/ErrorNotice";
import { LoadingState } from "../../components/LoadingState";
import { formatQuantity } from "../../components/format";
import { canDuplicateNode, formatCount } from "../../components/nodeActions";
import { OfflineBanner } from "../../components/OfflineBanner";
import { StatusMessage } from "../../components/StatusMessage";
import { useAsync } from "../../hooks/useAsync";
import { ContainerDeleteDialog } from "../containers/ContainerDeleteDialog";
import { ContainerFormDialog } from "../containers/ContainerFormDialog";
import { ContainerList } from "../containers/ContainerList";
import { collectSubtreeIds, defaultContainerId } from "../containers/containerTree";
import { MoveNodeDialog } from "../containers/MoveNodeDialog";
import { DeleteItemDialog } from "../items/DeleteItemDialog";
import { ItemFormDialog } from "../items/ItemFormDialog";
import { ItemList } from "../items/ItemList";
import {
  formatItemSortFieldLabel,
  formatSortDirectionLabel,
} from "../items/itemSort";

type DialogState =
  | { kind: "createContainer" }
  | { kind: "editContainer"; nodeId: string }
  | { kind: "createItem" }
  | { kind: "editItem"; nodeId: string }
  | { kind: "moveNode"; node: NodeSummaryDto }
  | { kind: "moveVirtualGroup"; group: VirtualItemGroupDto }
  | { kind: "deleteContainer"; node: NodeSummaryDto }
  | { kind: "deleteItem"; node: NodeSummaryDto }
  | { kind: "changePassword" }
  | null;

/** Every dialog except the password one needs the type catalog to render. */
function isEditorDialog(dialog: DialogState): boolean {
  return (
    dialog?.kind === "createContainer" ||
    dialog?.kind === "editContainer" ||
    dialog?.kind === "createItem" ||
    dialog?.kind === "editItem"
  );
}

export interface WorkspaceProps {
  canInstall?: boolean;
  onInstall?: () => void;
}

export function Workspace({ canInstall = false, onInstall }: WorkspaceProps = {}) {
  const { user, logout } = useAuth();

  const profileSelectId = useId();
  const globalGroupingId = useId();
  const globalSortFieldId = useId();
  const containerGroupingId = useId();
  const containerSortFieldId = useId();
  const containerSortDirectionId = useId();
  const headerControlsId = useId();
  const [isControlsOpen, setIsControlsOpen] = useState(false);
  const [selectedContainerId, setSelectedContainerId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<DialogState>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [profileOverride, setProfileOverride] = useState<string | null>(null);
  const [isSavingProfile, setIsSavingProfile] = useState(false);
  const [profileError, setProfileError] = useState<string | null>(null);
  const [virtualGroupingOverride, setVirtualGroupingOverride] = useState<boolean | null>(null);
  const [isSavingGrouping, setIsSavingGrouping] = useState(false);
  const [groupingError, setGroupingError] = useState<string | null>(null);
  const [globalItemSortOverride, setGlobalItemSortOverride] = useState<{
    field: ItemSortField;
    direction: SortDirection;
  } | null>(null);
  const [isSavingSort, setIsSavingSort] = useState(false);
  const [sortError, setSortError] = useState<string | null>(null);
  const [duplicatingNodeId, setDuplicatingNodeId] = useState<string | null>(null);
  const [duplicateError, setDuplicateError] = useState<string | null>(null);
  const isDuplicatingRef = useRef(false);
  const controlsToggleRef = useRef<HTMLButtonElement>(null);
  const controlsPanelRef = useRef<HTMLDivElement>(null);
  const workspaceRef = useRef<HTMLElement>(null);

  useEffect(() => {
    if (!isControlsOpen) {
      return;
    }

    const handleKeyDown = (event: KeyboardEvent): void => {
      if (
        event.key === "Escape" &&
        event.target instanceof Node &&
        controlsPanelRef.current?.contains(event.target) === true
      ) {
        event.stopPropagation();
        setIsControlsOpen(false);
        controlsToggleRef.current?.focus();
      }
    };

    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [isControlsOpen]);

  const loadTypes = useCallback((signal: AbortSignal) => getTypes(signal), []);
  const typesState = useAsync(loadTypes);
  const types = typesState.data;
  const profiles = useMemo(() => types?.profiles ?? [], [types]);
  const defaultProfileKey = profileOverride ?? types?.defaultProfileKey ?? "";
  const defaultProfileUnavailable =
    defaultProfileKey !== "" && !profiles.some((profile) => profile.key === defaultProfileKey);

  const loadContainers = useCallback((signal: AbortSignal) => getContainers(signal), []);
  const containersState = useAsync(loadContainers);
  const containers = useMemo(() => containersState.data ?? [], [containersState.data]);

  const { reload: reloadContainers } = containersState;
  const { reload: reloadTypes } = typesState;

  // The selected id is derived, never repaired by an effect: a container that
  // disappears falls back to the first container in path order.
  const effectiveContainerId = useMemo(() => {
    if (
      selectedContainerId !== null &&
      containers.some((container) => container.id === selectedContainerId)
    ) {
      return selectedContainerId;
    }
    return defaultContainerId(containers);
  }, [containers, selectedContainerId]);

  const loadChildren = useCallback(
    (signal: AbortSignal) =>
      effectiveContainerId === null
        ? Promise.resolve<ContainerChildrenViewDto | null>(null)
        : getContainerChildrenView(effectiveContainerId, signal),
    [effectiveContainerId],
  );
  const childrenState = useAsync(loadChildren);

  const loadPath = useCallback(
    (signal: AbortSignal) =>
      effectiveContainerId === null
        ? Promise.resolve<ContainerPathNodeDto[]>([])
        : getContainerPath(effectiveContainerId, signal),
    [effectiveContainerId],
  );
  const pathState = useAsync(loadPath);

  const { reload: reloadChildren } = childrenState;
  const { reload: reloadPath } = pathState;

  const refresh = useCallback(() => {
    setVirtualGroupingOverride(null);
    setGlobalItemSortOverride(null);
    reloadContainers();
    reloadChildren();
    reloadPath();
  }, [reloadContainers, reloadChildren, reloadPath]);

  const childrenView = childrenState.data;
  const globalVirtualGroupingEnabled =
    virtualGroupingOverride ??
    childrenView?.globalVirtualGroupingEnabled ??
    types?.virtualGroupingEnabled ??
    false;
  const globalItemSortField: ItemSortField =
    globalItemSortOverride?.field ??
    childrenView?.globalItemSortField ??
    types?.itemSortField ??
    "Name";
  const globalItemSortDirection: SortDirection =
    globalItemSortOverride?.direction ??
    childrenView?.globalItemSortDirection ??
    types?.itemSortDirection ??
    "Ascending";
  const childContainers = childrenView?.containers ?? [];
  const ungroupedItems = childrenView?.ungroupedItems ?? [];
  const virtualGroups = childrenView?.virtualGroups ?? [];
  const hasAnyItems = (childrenView?.items.length ?? 0) > 0;
  const directChildCount = childContainers.length + (childrenView?.items.length ?? 0);
  const selectedContainerChoice =
    containers.find((container) => container.id === effectiveContainerId) ?? null;
  const containerGroupingMode: VirtualGroupingMode =
    childrenView?.containerVirtualGroupingMode ??
    selectedContainerChoice?.virtualGroupingMode ??
    "Inherit";
  const containerItemSortField: ContainerItemSortField =
    childrenView?.containerItemSortField ??
    selectedContainerChoice?.itemSortField ??
    "Inherit";
  const containerItemSortDirection: ContainerSortDirection =
    childrenView?.containerItemSortDirection ??
    selectedContainerChoice?.itemSortDirection ??
    "Inherit";
  const effectiveItemSortField: ItemSortField =
    childrenView?.effectiveItemSortField ??
    (containerItemSortField === "Inherit" ? globalItemSortField : containerItemSortField);
  const effectiveItemSortDirection: SortDirection =
    childrenView?.effectiveItemSortDirection ??
    (containerItemSortDirection === "Inherit"
      ? globalItemSortDirection
      : containerItemSortDirection);

  // One banner for a failed refresh of data that is still on screen. A failure
  // with no data left to show is reported in place of the rows instead.
  const refreshError =
    (childrenState.data !== null ? childrenState.error : null) ??
    (containers.length > 0 ? containersState.error : null);

  const getWorkspaceFocusTarget = useCallback(() => workspaceRef.current, []);

  function selectContainer(containerId: string): void {
    setSelectedContainerId(containerId);
    setVirtualGroupingOverride(null);
    setGlobalItemSortOverride(null);
    setNotice(null);
    setDuplicateError(null);
    setGroupingError(null);
    setSortError(null);
  }

  function openDialog(next: Exclude<DialogState, null>): void {
    setDuplicateError(null);
    setGroupingError(null);
    setSortError(null);
    setDialog(next);
  }

  function retryTypes(): void {
    // An editor cannot render without the catalog, so drop a pending one rather
    // than letting it pop open once the retry succeeds.
    setDuplicateError(null);
    setDialog((current) => (isEditorDialog(current) ? null : current));
    reloadTypes();
  }

  function handleSaved(message: string): void {
    setDialog(null);
    setNotice(message);
    setDuplicateError(null);
    refresh();
  }

  function handleContainerDeleted(deleted: NodeSummaryDto, message: string): void {
    setDialog(null);
    setNotice(message);
    setDuplicateError(null);

    const wasInsideDeletedSubtree =
      effectiveContainerId !== null &&
      collectSubtreeIds(containers, deleted.id).has(effectiveContainerId);
    if (wasInsideDeletedSubtree) {
      const fallback = containers.filter((container) => container.id !== deleted.id);
      setSelectedContainerId(
        deleted.parentContainerId ?? defaultContainerId(fallback),
      );
    }

    refresh();
  }

  async function handleDuplicate(node: NodeSummaryDto): Promise<void> {
    if (!canDuplicateNode(node) || isDuplicatingRef.current) {
      return;
    }

    isDuplicatingRef.current = true;
    setDuplicatingNodeId(node.id);
    setDialog(null);
    setNotice(null);
    setDuplicateError(null);

    try {
      if (node.kind === "Container") {
        await duplicateContainer(node.id);
      } else {
        await duplicateItem(node.id);
      }
      setNotice(`"${node.name}" duplicated.`);
      refresh();
    } catch (error) {
      setDuplicateError(toApiError(error).message);
    } finally {
      isDuplicatingRef.current = false;
      setDuplicatingNodeId(null);
    }
  }

  async function handleDefaultProfileChange(nextProfileKey: string): Promise<void> {
    setProfileError(null);
    setDuplicateError(null);
    setIsSavingProfile(true);
    try {
      const updated = await updateDefaultProfile(nextProfileKey);
      setProfileOverride(updated.defaultProfileKey);
      const profileName =
        profiles.find((profile) => profile.key === updated.defaultProfileKey)?.name ??
        updated.defaultProfileKey;
      setNotice(`Database profile set to "${profileName}".`);
    } catch (error) {
      setProfileError(toApiError(error).message);
    } finally {
      setIsSavingProfile(false);
    }
  }

  async function handleGlobalVirtualGroupingChange(enabled: boolean): Promise<void> {
    setGroupingError(null);
    setDuplicateError(null);
    setIsSavingGrouping(true);
    try {
      const updated = await updateVirtualGrouping(enabled);
      setVirtualGroupingOverride(updated.virtualGroupingEnabled);
      setNotice(
        updated.virtualGroupingEnabled
          ? "Virtual item grouping enabled."
          : "Virtual item grouping disabled.",
      );
      reloadChildren();
    } catch (error) {
      setGroupingError(toApiError(error).message);
    } finally {
      setIsSavingGrouping(false);
    }
  }

  async function handleContainerGroupingChange(mode: VirtualGroupingMode): Promise<void> {
    if (effectiveContainerId === null) {
      return;
    }

    setGroupingError(null);
    setDuplicateError(null);
    setIsSavingGrouping(true);
    try {
      await updateContainerVirtualGrouping(effectiveContainerId, mode);
      setNotice(
        mode === "Enabled"
          ? "Container grouping set to Always group."
          : mode === "Disabled"
            ? "Container grouping set to Never group."
            : "Container grouping set to Inherit global.",
      );
      refresh();
    } catch (error) {
      setGroupingError(toApiError(error).message);
    } finally {
      setIsSavingGrouping(false);
    }
  }

  async function handleGlobalItemSortChange(
    field: ItemSortField,
    direction: SortDirection,
  ): Promise<void> {
    setSortError(null);
    setDuplicateError(null);
    setIsSavingSort(true);
    try {
      const updated = await updateGlobalItemSort(field, direction);
      setGlobalItemSortOverride({
        field: updated.itemSortField,
        direction: updated.itemSortDirection,
      });
      setNotice(
        `Default item sort set to ${formatItemSortFieldLabel(updated.itemSortField)} (${formatSortDirectionLabel(updated.itemSortDirection).toLowerCase()}).`,
      );
      reloadChildren();
    } catch (error) {
      setSortError(toApiError(error).message);
    } finally {
      setIsSavingSort(false);
    }
  }

  async function handleContainerItemSortChange(
    field: ContainerItemSortField,
    direction: ContainerSortDirection,
  ): Promise<void> {
    if (effectiveContainerId === null) {
      return;
    }

    setSortError(null);
    setDuplicateError(null);
    setIsSavingSort(true);
    try {
      await updateContainerItemSort(effectiveContainerId, field, direction);
      const fieldLabel =
        field === "Inherit" ? "Inherit global" : formatItemSortFieldLabel(field);
      const directionLabel =
        direction === "Inherit" ? "inherit global" : formatSortDirectionLabel(direction).toLowerCase();
      setNotice(`Container item sort set to ${fieldLabel} (${directionLabel}).`);
      refresh();
    } catch (error) {
      setSortError(toApiError(error).message);
    } finally {
      setIsSavingSort(false);
    }
  }

  return (
    <div className="app-shell">
      <header className="app-header">
        <div className="app-header__bar">
          <div className="app-header__brand">
            <span className="app-title">Inventory Manager</span>
            {user !== null && <span className="app-user">{user.userName}</span>}
          </div>
          <button
            ref={controlsToggleRef}
            type="button"
            className="btn btn-small app-header__toggle"
            aria-expanded={isControlsOpen}
            aria-controls={headerControlsId}
            onClick={() => {
              setIsControlsOpen((open) => !open);
            }}
          >
            Controls{" "}
            <span className="app-header__chevron" aria-hidden="true">
              {isControlsOpen ? "▴" : "▾"}
            </span>
          </button>
        </div>
        {isControlsOpen && (
          <div
            ref={controlsPanelRef}
            id={headerControlsId}
            className="app-header__controls"
          >
            <ContainerSelect
              label="Container"
              containers={containers}
              value={effectiveContainerId ?? ""}
              onChange={selectContainer}
              disabled={containers.length === 0}
            />
            {profiles.length > 0 && (
              <div className="field">
                <label className="field-label" htmlFor={profileSelectId}>
                  Profile
                </label>
                <select
                  id={profileSelectId}
                  value={defaultProfileKey}
                  disabled={isSavingProfile}
                  onChange={(event) => {
                    void handleDefaultProfileChange(event.target.value);
                  }}
                >
                  {defaultProfileUnavailable && (
                    <option value={defaultProfileKey} disabled>
                      {defaultProfileKey} (unavailable)
                    </option>
                  )}
                  {profiles.map((profile) => (
                    <option key={profile.key} value={profile.key}>
                      {profile.name}
                    </option>
                  ))}
                </select>
              </div>
            )}
            <div className="field field-checkbox">
              <label className="checkbox" htmlFor={globalGroupingId}>
                <input
                  id={globalGroupingId}
                  type="checkbox"
                  checked={globalVirtualGroupingEnabled}
                  disabled={types === null || isSavingGrouping}
                  onChange={(event) => {
                    void handleGlobalVirtualGroupingChange(event.target.checked);
                  }}
                />
                Group items
              </label>
            </div>
            <div className="field field-sort">
              <label className="field-label" htmlFor={globalSortFieldId}>
                Sort
              </label>
              <div className="sort-control-row">
                <select
                  id={globalSortFieldId}
                  value={globalItemSortField}
                  disabled={types === null || isSavingSort}
                  onChange={(event) => {
                    void handleGlobalItemSortChange(
                      event.target.value as ItemSortField,
                      globalItemSortDirection,
                    );
                  }}
                >
                  <option value="Name">Name</option>
                  <option value="ExpiryDate">Expiry date</option>
                  <option value="MaintenanceDate">Maintenance date</option>
                </select>
                <button
                  type="button"
                  className="btn btn-small sort-direction-btn"
                  disabled={types === null || isSavingSort}
                  aria-pressed={globalItemSortDirection === "Descending"}
                  aria-label={`Sort direction: ${globalItemSortDirection}`}
                  title={globalItemSortDirection}
                  onClick={() => {
                    const nextDirection: SortDirection =
                      globalItemSortDirection === "Ascending" ? "Descending" : "Ascending";
                    void handleGlobalItemSortChange(globalItemSortField, nextDirection);
                  }}
                >
                  {globalItemSortDirection === "Ascending" ? "Asc" : "Desc"}
                </button>
              </div>
            </div>
            <div className="app-header__buttons">
              {canInstall && onInstall !== undefined && (
                <button
                  type="button"
                  className="btn btn-small"
                  onClick={onInstall}
                >
                  Install app
                </button>
              )}
              <button
                type="button"
                className="btn btn-small"
                onClick={() => {
                  setIsControlsOpen(false);
                  openDialog({ kind: "changePassword" });
                }}
              >
                Change password
              </button>
              <button
                type="button"
                className="btn btn-small"
                onClick={() => {
                  void logout();
                }}
              >
                Log out
              </button>
            </div>
          </div>
        )}
      </header>

      <main className="workspace" ref={workspaceRef} tabIndex={-1}>
        <OfflineBanner />
        {profileError !== null && (
          <ErrorNotice
            message={profileError}
            onRetry={() => {
              setProfileError(null);
            }}
          />
        )}
        {groupingError !== null && (
          <ErrorNotice
            message={groupingError}
            onDismiss={() => {
              setGroupingError(null);
            }}
          />
        )}
        {sortError !== null && (
          <ErrorNotice
            message={sortError}
            onDismiss={() => {
              setSortError(null);
            }}
          />
        )}
        {duplicateError !== null && (
          <ErrorNotice
            message={duplicateError}
            onDismiss={() => {
              setDuplicateError(null);
            }}
          />
        )}
        {notice !== null && (
          <StatusMessage
            message={notice}
            onDismiss={() => {
              setNotice(null);
            }}
          />
        )}

        {containersState.isLoading && containers.length === 0 ? (
          <LoadingState label="Loading containers…" />
        ) : containers.length === 0 && containersState.error !== null ? (
          <ErrorNotice message={containersState.error.message} onRetry={reloadContainers} />
        ) : effectiveContainerId === null ? (
          <p className="muted">No containers are available yet.</p>
        ) : (
          <>
            {refreshError !== null && (
              <ErrorNotice message={refreshError.message} onRetry={refresh} />
            )}

            {pathState.data !== null && pathState.data.length > 0 && (
              <Breadcrumb path={pathState.data} onSelect={selectContainer} />
            )}

            {childrenView !== null && (
              <p className="container-summary">
                {formatCount(directChildCount, "direct child", "direct children")}
                {" · "}
                {formatCount(childrenView.totalItemCount ?? 0, "total item", "total items")}
                {" · "}
                {`Total quantity ${formatQuantity(childrenView.totalItemQuantity ?? 0)}`}
                {" (including items in sub-containers)"}
              </p>
            )}

            <div className="toolbar">
              <button
                type="button"
                className="btn btn-primary"
                disabled={types === null}
                onClick={() => {
                  openDialog({ kind: "createContainer" });
                }}
              >
                New container
              </button>
              <button
                type="button"
                className="btn"
                disabled={types === null}
                onClick={() => {
                  openDialog({ kind: "createItem" });
                }}
              >
                New item
              </button>
              <div className="toolbar-controls">
                <div className="toolbar-group">
                  <label className="field-label" htmlFor={containerGroupingId}>
                    Grouping
                  </label>
                  <select
                    id={containerGroupingId}
                    value={containerGroupingMode}
                    disabled={isSavingGrouping || childrenView === null}
                    onChange={(event) => {
                      void handleContainerGroupingChange(
                        event.target.value as VirtualGroupingMode,
                      );
                    }}
                  >
                    <option value="Inherit">
                      {globalVirtualGroupingEnabled ? "Inherit (On)" : "Inherit (Off)"}
                    </option>
                    <option value="Enabled">Always group</option>
                    <option value="Disabled">Never group</option>
                  </select>
                </div>
                <div className="toolbar-group">
                  <label className="field-label" htmlFor={containerSortFieldId}>
                    Sort items
                  </label>
                  <select
                    id={containerSortFieldId}
                    value={containerItemSortField}
                    disabled={isSavingSort || childrenView === null}
                    onChange={(event) => {
                      void handleContainerItemSortChange(
                        event.target.value as ContainerItemSortField,
                        containerItemSortDirection,
                      );
                    }}
                  >
                    <option value="Inherit">
                      {`Inherit (${formatItemSortFieldLabel(globalItemSortField)})`}
                    </option>
                    <option value="Name">Name</option>
                    <option value="ExpiryDate">Expiry date</option>
                    <option value="MaintenanceDate">Maintenance date</option>
                  </select>
                  <label className="field-label" htmlFor={containerSortDirectionId}>
                    Order
                  </label>
                  <select
                    id={containerSortDirectionId}
                    value={containerItemSortDirection}
                    disabled={isSavingSort || childrenView === null}
                    onChange={(event) => {
                      void handleContainerItemSortChange(
                        containerItemSortField,
                        event.target.value as ContainerSortDirection,
                      );
                    }}
                  >
                    <option value="Inherit">
                      {`Inherit (${formatSortDirectionLabel(globalItemSortDirection)})`}
                    </option>
                    <option value="Ascending">Ascending</option>
                    <option value="Descending">Descending</option>
                  </select>
                </div>
              </div>
            </div>

            {typesState.error !== null && (
              <ErrorNotice
                message={`Item and container types could not be loaded. ${typesState.error.message}`}
                onRetry={retryTypes}
              />
            )}

            {childrenState.data === null ? (
              childrenState.error !== null ? (
                <ErrorNotice message={childrenState.error.message} onRetry={reloadChildren} />
              ) : (
                <LoadingState label="Loading contents…" />
              )
            ) : (
              <div className="panels">
                {childContainers.length > 0 && (
                  <ContainerList
                    containers={childContainers}
                    typesReady={types !== null}
                    duplicatingNodeId={duplicatingNodeId}
                    onOpen={selectContainer}
                    onEdit={(node) => {
                      openDialog({ kind: "editContainer", nodeId: node.id });
                    }}
                    onDuplicate={(node) => {
                      void handleDuplicate(node);
                    }}
                    onMove={(node) => {
                      openDialog({ kind: "moveNode", node });
                    }}
                    onDelete={(node) => {
                      openDialog({ kind: "deleteContainer", node });
                    }}
                  />
                )}

                {hasAnyItems && (
                  <ItemList
                    containerId={effectiveContainerId}
                    items={ungroupedItems}
                    virtualGroups={virtualGroups}
                    sortField={effectiveItemSortField}
                    sortDirection={effectiveItemSortDirection}
                    typesReady={types !== null}
                    duplicatingNodeId={duplicatingNodeId}
                    onEdit={(node) => {
                      openDialog({ kind: "editItem", nodeId: node.id });
                    }}
                    onDuplicate={(node) => {
                      void handleDuplicate(node);
                    }}
                    onMove={(node) => {
                      openDialog({ kind: "moveNode", node });
                    }}
                    onMoveGroup={(group) => {
                      openDialog({ kind: "moveVirtualGroup", group });
                    }}
                    onDelete={(node) => {
                      openDialog({ kind: "deleteItem", node });
                    }}
                  />
                )}

                {childContainers.length === 0 && !hasAnyItems && (
                  <p className="empty">This container is empty.</p>
                )}
              </div>
            )}
          </>
        )}
      </main>

      {dialog?.kind === "changePassword" && (
        <ChangePasswordDialog
          onClose={() => {
            setDialog(null);
          }}
        />
      )}

      {dialog?.kind === "createContainer" && types !== null && (
        <ContainerFormDialog
          containerId={null}
          containers={containers}
          containerTypes={types.containerTypes}
          defaultParentId={effectiveContainerId}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          globalVirtualGroupingEnabled={globalVirtualGroupingEnabled}
          globalItemSortField={globalItemSortField}
          globalItemSortDirection={globalItemSortDirection}
          onCancel={() => {
            setDialog(null);
          }}
          onSaved={handleSaved}
        />
      )}

      {dialog?.kind === "editContainer" && types !== null && (
        <ContainerFormDialog
          containerId={dialog.nodeId}
          containers={containers}
          containerTypes={types.containerTypes}
          defaultParentId={effectiveContainerId}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          globalVirtualGroupingEnabled={globalVirtualGroupingEnabled}
          globalItemSortField={globalItemSortField}
          globalItemSortDirection={globalItemSortDirection}
          onCancel={() => {
            setDialog(null);
          }}
          onSaved={handleSaved}
        />
      )}

      {dialog?.kind === "createItem" && types !== null && (
        <ItemFormDialog
          itemId={null}
          itemTypes={types.itemTypes}
          containers={containers}
          defaultContainerId={effectiveContainerId}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          onCancel={() => {
            setDialog(null);
          }}
          onSaved={handleSaved}
          onRequestDuplicate={(node) => {
            void handleDuplicate(node);
          }}
          onRequestMove={(node) => {
            openDialog({ kind: "moveNode", node });
          }}
          onRequestDelete={(node) => {
            openDialog({ kind: "deleteItem", node });
          }}
        />
      )}

      {dialog?.kind === "editItem" && types !== null && (
        <ItemFormDialog
          itemId={dialog.nodeId}
          itemTypes={types.itemTypes}
          containers={containers}
          defaultContainerId={effectiveContainerId}
          profiles={profiles}
          defaultProfileKey={defaultProfileKey}
          duplicatingNodeId={duplicatingNodeId}
          onCancel={() => {
            setDialog(null);
          }}
          onSaved={handleSaved}
          onRequestDuplicate={(node) => {
            void handleDuplicate(node);
          }}
          onRequestMove={(node) => {
            openDialog({ kind: "moveNode", node });
          }}
          onRequestDelete={(node) => {
            openDialog({ kind: "deleteItem", node });
          }}
        />
      )}

      {dialog?.kind === "moveNode" && (
        <MoveNodeDialog
          node={dialog.node}
          containers={containers}
          getReturnFocus={getWorkspaceFocusTarget}
          onCancel={() => {
            setDialog(null);
          }}
          onMoved={handleSaved}
        />
      )}

      {dialog?.kind === "moveVirtualGroup" && (
        <MoveNodeDialog
          virtualGroup={dialog.group}
          containers={containers}
          getReturnFocus={getWorkspaceFocusTarget}
          onCancel={() => {
            setDialog(null);
          }}
          onMoved={handleSaved}
        />
      )}

      {dialog?.kind === "deleteContainer" && (
        <ContainerDeleteDialog
          node={dialog.node}
          getReturnFocus={getWorkspaceFocusTarget}
          onCancel={() => {
            setDialog(null);
          }}
          onDeleted={(message) => {
            handleContainerDeleted(dialog.node, message);
          }}
        />
      )}

      {dialog?.kind === "deleteItem" && (
        <DeleteItemDialog
          node={dialog.node}
          getReturnFocus={getWorkspaceFocusTarget}
          onCancel={() => {
            setDialog(null);
          }}
          onDeleted={handleSaved}
        />
      )}
    </div>
  );
}
