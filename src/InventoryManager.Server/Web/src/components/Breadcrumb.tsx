import type { ContainerPathNodeDto } from "../api/types";

export function Breadcrumb({
  path,
  onSelect,
}: {
  path: readonly ContainerPathNodeDto[];
  onSelect: (containerId: string) => void;
}) {
  return (
    <nav className="breadcrumb" aria-label="Container path">
      <ol>
        {path.map((node, index) => {
          const isLast = index === path.length - 1;
          return (
            <li key={node.id}>
              {isLast ? (
                <span aria-current="page">{node.name}</span>
              ) : (
                <button
                  type="button"
                  className="link-button"
                  onClick={() => {
                    onSelect(node.id);
                  }}
                >
                  {node.name}
                </button>
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
