import { useCallback, useId, useMemo, useRef, useState } from "react";
import { getTypes, updateDefaultProfile } from "../../api/catalogApi";
import { toApiError } from "../../api/client";
import { getContainerChildren, getContainerPath, getContainers } from "../../api/nodesApi";
import type { ContainerPathNodeDto, NodeSummaryDto } from "../../api/types";
import { ChangePasswordDialog } from "../../auth/ChangePasswordDialog";
import { useAuth } from "../../auth/useAuth";
import { Breadcrumb } from "../../components/Breadcrumb";
import { ContainerSelect } from "../../components/ContainerSelect";
import { ErrorNotice } from "../../components/ErrorNotice";
import { LoadingState } from "../../components/LoadingState";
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

type DialogState =
  | { kind: "createContainer" }
  | { kind: "editContainer"; nodeId: string }
  | { kind: "createItem" }
  | { kind: "editItem"; nodeId: string }
  | { kind: "moveNode"; node: NodeSummaryDto }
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

export function Workspace() {
  const { user, logout } = useAuth();

  const profileSelectId = useId();
  const [selectedContainerId, setSelectedContainerId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<DialogState>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [profileOverride, setProfileOverride] = useState<string | null>(null);
  const [isSavingProfile, setIsSavingProfile] = useState(false);
  const [profileError, setProfileError] = useState<string | null>(null);
  const workspaceRef = useRef<HTMLElement>(null);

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
        ? Promise.resolve<NodeSummaryDto[]>([])
        : getContainerChildren(effectiveContainerId, signal),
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
    reloadContainers();
    reloadChildren();
    reloadPath();
  }, [reloadContainers, reloadChildren, reloadPath]);

  const children = childrenState.data ?? [];
  const childContainers = children.filter((node) => node.kind === "Container");
  const childItems = children.filter((node) => node.kind === "Item");

  // One banner for a failed refresh of data that is still on screen. A failure
  // with no data left to show is reported in place of the rows instead.
  const refreshError =
    (childrenState.data !== null ? childrenState.error : null) ??
    (containers.length > 0 ? containersState.error : null);

  const getWorkspaceFocusTarget = useCallback(() => workspaceRef.current, []);

  function selectContainer(containerId: string): void {
    setSelectedContainerId(containerId);
    setNotice(null);
  }

  function retryTypes(): void {
    // An editor cannot render without the catalog, so drop a pending one rather
    // than letting it pop open once the retry succeeds.
    setDialog((current) => (isEditorDialog(current) ? null : current));
    reloadTypes();
  }

  function handleSaved(message: string): void {
    setDialog(null);
    setNotice(message);
    refresh();
  }

  function handleContainerDeleted(deleted: NodeSummaryDto, message: string): void {
    setDialog(null);
    setNotice(message);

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

  async function handleDefaultProfileChange(nextProfileKey: string): Promise<void> {
    setProfileError(null);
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

  return (
    <div className="app-shell">
      <header className="app-header">
        <div className="app-header__brand">
          <span className="app-title">Inventory Manager</span>
          {user !== null && <span className="app-user">{user.userName}</span>}
        </div>
        <div className="app-header__controls">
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
          <div className="app-header__buttons">
            <button
              type="button"
              className="btn btn-small"
              onClick={() => {
                setDialog({ kind: "changePassword" });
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

            <div className="toolbar">
              <button
                type="button"
                className="btn btn-primary"
                disabled={types === null}
                onClick={() => {
                  setDialog({ kind: "createContainer" });
                }}
              >
                New container
              </button>
              <button
                type="button"
                className="btn"
                disabled={types === null}
                onClick={() => {
                  setDialog({ kind: "createItem" });
                }}
              >
                New item
              </button>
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
                    onOpen={selectContainer}
                    onEdit={(node) => {
                      setDialog({ kind: "editContainer", nodeId: node.id });
                    }}
                    onMove={(node) => {
                      setDialog({ kind: "moveNode", node });
                    }}
                    onDelete={(node) => {
                      setDialog({ kind: "deleteContainer", node });
                    }}
                  />
                )}

                {childItems.length > 0 && (
                  <ItemList
                    items={childItems}
                    typesReady={types !== null}
                    onEdit={(node) => {
                      setDialog({ kind: "editItem", nodeId: node.id });
                    }}
                    onMove={(node) => {
                      setDialog({ kind: "moveNode", node });
                    }}
                    onDelete={(node) => {
                      setDialog({ kind: "deleteItem", node });
                    }}
                  />
                )}

                {childContainers.length === 0 && childItems.length === 0 && (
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
          onRequestMove={(node) => {
            setDialog({ kind: "moveNode", node });
          }}
          onRequestDelete={(node) => {
            setDialog({ kind: "deleteItem", node });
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
          onCancel={() => {
            setDialog(null);
          }}
          onSaved={handleSaved}
          onRequestMove={(node) => {
            setDialog({ kind: "moveNode", node });
          }}
          onRequestDelete={(node) => {
            setDialog({ kind: "deleteItem", node });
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
