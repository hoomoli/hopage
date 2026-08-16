import type { ServiceItem } from "@/api/types";
import { ServiceGrid } from "@/components/ServiceGrid";
import { useI18n } from "@/i18n";
import {
  getGroupColumnCount,
  getGroupPanelWidth,
  getResponsiveColumnCap,
  packRectangles,
} from "@/lib/grouped-panel-layout";
import type { ServiceGroup } from "@/lib/service-layout";
import {
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react";

type ServiceCollectionProps = {
  title: string;
  groups: ServiceGroup<ServiceItem>[];
  grouped: boolean;
  editMode: boolean;
  serviceDragEnabled: boolean;
  onEdit: (service: ServiceItem) => void;
  onDelete: (service: ServiceItem) => void;
  onOpen: (service: ServiceItem) => void;
  onReorderServices: (ids: string[]) => void;
};

export function ServiceCollection({
  title,
  groups,
  grouped,
  editMode,
  serviceDragEnabled,
  onEdit,
  onDelete,
  onOpen,
  onReorderServices,
}: ServiceCollectionProps) {
  const { t } = useI18n();

  if (!grouped) {
    const services = groups.flatMap((group) => group.services);
    return (
      <ServiceGrid
        title={title}
        services={services}
        editMode={editMode}
        sortable={serviceDragEnabled}
        onEdit={onEdit}
        onDelete={onDelete}
        onOpen={onOpen}
        onReorder={onReorderServices}
      />
    );
  }

  const visibleGroups = groups.filter((group) => group.services.length > 0);
  if (visibleGroups.length === 0) return null;

  return (
    <GroupedServiceCollection
      groups={visibleGroups}
      editMode={editMode}
      serviceDragEnabled={serviceDragEnabled}
      onEdit={onEdit}
      onDelete={onDelete}
      onOpen={onOpen}
      onReorderServices={onReorderServices}
    />
  );
}

type GroupedServiceCollectionProps = Omit<ServiceCollectionProps, "title" | "grouped">;

type PanelLayout = {
  key: string;
  columns: number;
  width: number;
  height: number | null;
  x: number | null;
  y: number | null;
};

type GroupedLayout = {
  containerWidth: number;
  panels: PanelLayout[];
  totalHeight: number | null;
};

const emptyLayout: GroupedLayout = {
  containerWidth: 0,
  panels: [],
  totalHeight: null,
};

const useIsomorphicLayoutEffect = typeof window === "undefined" ? useEffect : useLayoutEffect;

function GroupedServiceCollection({
  groups,
  editMode,
  serviceDragEnabled,
  onEdit,
  onDelete,
  onOpen,
  onReorderServices,
}: GroupedServiceCollectionProps) {
  const { t } = useI18n();
  const layoutRef = useRef<HTMLDivElement>(null);
  const collectionRef = useRef<HTMLDivElement>(null);
  const panelRefs = useRef(new Map<string, HTMLElement>());
  const [layout, setLayout] = useState<GroupedLayout>(emptyLayout);
  const layoutStateRef = useRef(layout);
  layoutStateRef.current = layout;

  const groupShapeKey = JSON.stringify(
    groups.map((group) => [group.key, group.services.length]),
  );
  const panelShapeKey = JSON.stringify(
    layout.panels.map((panel) => [panel.key, panel.columns, panel.width]),
  );

  useIsomorphicLayoutEffect(() => {
    if (typeof window === "undefined") return;

    let animationFrame: number | null = null;
    let disposed = false;

    function commit(next: GroupedLayout) {
      setLayout((current) => layoutsEqual(current, next) ? current : next);
    }

    function measure() {
      if (disposed) return;

      const layoutElement = layoutRef.current;
      const collectionElement = collectionRef.current;
      const containerWidth = layoutElement?.getBoundingClientRect().width ?? 0;
      if (!layoutElement || !collectionElement ||
          !Number.isFinite(containerWidth) || containerWidth <= 0) {
        commit(emptyLayout);
        return;
      }

      const columnCap = getResponsiveColumnCap(containerWidth);
      const panelShapes = groups.map((group) => {
        const columns = getGroupColumnCount(group.services.length, columnCap);
        return {
          key: group.key,
          columns,
          width: getGroupPanelWidth(columns, containerWidth),
        };
      });
      const current = layoutStateRef.current;
      const shapesChanged = current.containerWidth !== containerWidth ||
        current.panels.length !== panelShapes.length ||
        panelShapes.some((panel, index) => {
          const previous = current.panels[index];
          return previous?.key !== panel.key ||
            previous.columns !== panel.columns ||
            previous.width !== panel.width;
        });

      if (shapesChanged) {
        commit({
          containerWidth,
          panels: panelShapes.map((panel) => ({ ...panel, height: null, x: null, y: null })),
          totalHeight: null,
        });
        scheduleMeasurement();
        return;
      }

      const measuredPanels = panelShapes.map((panel) => {
        const element = panelRefs.current.get(panel.key);
        const height = element && collectionElement.contains(element)
          ? element.getBoundingClientRect().height
          : Number.NaN;
        return { ...panel, height, x: null, y: null };
      });
      const allMeasured = measuredPanels.every((panel) =>
        Number.isFinite(panel.height) && panel.height > 0,
      );
      if (!allMeasured) {
        commit({
          containerWidth,
          panels: measuredPanels.map((panel) => ({
            ...panel,
            height: Number.isFinite(panel.height) && panel.height > 0 ? panel.height : null,
          })),
          totalHeight: null,
        });
        return;
      }

      const packed = packRectangles(
        containerWidth,
        measuredPanels.map((panel) => ({
          key: panel.key,
          width: panel.width,
          height: panel.height as number,
        })),
      );
      if (packed === null || !isValidPacking(packed, panelShapes, containerWidth)) {
        commit({ containerWidth, panels: measuredPanels, totalHeight: null });
        return;
      }

      commit({
        containerWidth,
        panels: measuredPanels.map((panel, index) => ({
          ...panel,
          x: packed.placements[index].x,
          y: packed.placements[index].y,
        })),
        totalHeight: packed.height,
      });
    }

    function scheduleMeasurement() {
      if (animationFrame !== null) return;
      animationFrame = window.requestAnimationFrame(() => {
        animationFrame = null;
        measure();
      });
    }

    let observer: ResizeObserver | null = null;
    if (typeof ResizeObserver !== "undefined") {
      observer = new ResizeObserver(scheduleMeasurement);
      if (layoutRef.current) observer.observe(layoutRef.current);
      for (const panel of panelRefs.current.values()) observer.observe(panel);
    } else {
      window.addEventListener("resize", scheduleMeasurement);
    }
    scheduleMeasurement();

    return () => {
      disposed = true;
      if (animationFrame !== null) window.cancelAnimationFrame(animationFrame);
      observer?.disconnect();
      if (!observer) window.removeEventListener("resize", scheduleMeasurement);
    };
  }, [groupShapeKey, panelShapeKey]);

  const packed = hasPackedLayout(layout, groups);

  return (
    <div ref={layoutRef} className="service-group-layout">
      <div
        ref={collectionRef}
        className="service-group-collection"
        data-packed={packed ? "true" : undefined}
        style={packed ? { height: `${layout.totalHeight}px` } : undefined}
      >
        {groups.map((group, index) => {
          const panel = layout.panels[index]?.key === group.key ? layout.panels[index] : undefined;
          const panelStyle = panel ? {
            width: `${panel.width}px`,
            left: packed ? `${panel.x}px` : undefined,
            top: packed ? `${panel.y}px` : undefined,
          } : undefined;

          return (
            <section
              key={group.key}
              ref={(element) => {
                if (element) panelRefs.current.set(group.key, element);
                else panelRefs.current.delete(group.key);
              }}
              className="service-group-panel relative min-w-0"
              data-group-key={group.key}
              data-service-columns={panel?.columns}
              style={panelStyle}
            >
              <ServiceGrid
                columns={panel?.columns}
                title={groupLabel(group.key, t("serviceView.ungrouped"))}
                services={group.services}
                editMode={editMode}
                sortable={serviceDragEnabled}
                onEdit={onEdit}
                onDelete={onDelete}
                onOpen={onOpen}
                onReorder={onReorderServices}
              />
            </section>
          );
        })}
      </div>
    </div>
  );
}

function hasPackedLayout(
  layout: GroupedLayout,
  groups: ServiceGroup<ServiceItem>[],
) {
  if (!Number.isFinite(layout.containerWidth) || layout.containerWidth <= 0 ||
      !Number.isFinite(layout.totalHeight) || (layout.totalHeight ?? -1) < 0 ||
      layout.panels.length !== groups.length) {
    return false;
  }

  const columnCap = getResponsiveColumnCap(layout.containerWidth);
  return groups.every((group, index) => {
    const panel = layout.panels[index];
    const columns = getGroupColumnCount(group.services.length, columnCap);
    const width = getGroupPanelWidth(columns, layout.containerWidth);
    return panel.key === group.key &&
      panel.columns === columns && panel.width === width &&
      Number.isFinite(panel.height) && (panel.height ?? 0) > 0 &&
      Number.isFinite(panel.x) && (panel.x ?? -1) >= 0 &&
      Number.isFinite(panel.y) && (panel.y ?? -1) >= 0 &&
      (panel.x ?? 0) + panel.width <= layout.containerWidth &&
      (panel.y ?? 0) + (panel.height ?? 0) <= (layout.totalHeight ?? 0);
  });
}

function layoutsEqual(left: GroupedLayout, right: GroupedLayout) {
  return left.containerWidth === right.containerWidth &&
    left.totalHeight === right.totalHeight &&
    left.panels.length === right.panels.length &&
    left.panels.every((panel, index) => {
      const other = right.panels[index];
      return panel.key === other.key &&
        panel.columns === other.columns &&
        panel.width === other.width &&
        panel.height === other.height &&
        panel.x === other.x &&
        panel.y === other.y;
    });
}

function isValidPacking(
  packed: ReturnType<typeof packRectangles>,
  panels: Array<{ key: string; width: number }>,
  containerWidth: number,
) {
  return packed !== null &&
    Number.isFinite(packed.height) && packed.height >= 0 &&
    packed.placements.length === panels.length &&
    packed.placements.every((placement, index) => {
      const panel = panels[index];
      return placement.key === panel.key &&
        placement.width === panel.width &&
        Number.isFinite(placement.height) && placement.height > 0 &&
        Number.isFinite(placement.x) && placement.x >= 0 &&
        Number.isFinite(placement.y) && placement.y >= 0 &&
        placement.x + placement.width <= containerWidth &&
        placement.y + placement.height <= packed.height;
    });
}

function groupLabel(key: string, ungrouped: string) {
  return key || ungrouped;
}
