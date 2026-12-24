import {
  DndContext,
  KeyboardSensor,
  PointerSensor,
  TouchSensor,
  closestCenter,
  useSensor,
  useSensors,
  type DragEndEvent,
} from "@dnd-kit/core";
import {
  SortableContext,
  arrayMove,
  rectSortingStrategy,
  sortableKeyboardCoordinates,
  useSortable,
} from "@dnd-kit/sortable";
import { CSS } from "@dnd-kit/utilities";
import type { CSSProperties } from "react";
import type { ServiceItem } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { ServiceTile } from "@/components/ServiceTile";
import { cn } from "@/lib/utils";

type ServiceGridProps = {
  title: string;
  services: ServiceItem[];
  columns?: number;
  editMode?: boolean;
  sortable?: boolean;
  onEdit?: (service: ServiceItem) => void;
  onDelete?: (service: ServiceItem) => void;
  onOpen?: (service: ServiceItem) => void;
  onReorder?: (ids: string[]) => void;
};

export function ServiceGrid({
  title,
  services,
  columns,
  editMode = false,
  sortable = false,
  onEdit,
  onDelete,
  onOpen,
  onReorder,
}: ServiceGridProps) {
  const groupedColumns = columns && columns > 0 ? columns : undefined;
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 6 } }),
    useSensor(TouchSensor, { activationConstraint: { delay: 180, tolerance: 8 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );

  if (services.length === 0) {
    return null;
  }

  const ids = services.map((service) => service.id);

  function handleDragEnd(event: DragEndEvent) {
    if (!sortable || !event.over || event.active.id === event.over.id) return;
    const oldIndex = ids.indexOf(String(event.active.id));
    const newIndex = ids.indexOf(String(event.over.id));
    if (oldIndex < 0 || newIndex < 0) return;
    onReorder?.(arrayMove(ids, oldIndex, newIndex));
  }

  return (
    <section className="min-w-0">
      <div className="mb-3.5 flex items-center justify-between gap-3 px-0.5">
        <div className="flex min-w-0 items-center gap-2.5">
          <span className="size-2 shrink-0 rounded-full bg-primary shadow-[0_0_0_3px_rgba(0,122,255,.12)]" />
          <h2 className="truncate text-sm font-semibold">{title}</h2>
          <Badge className="text-muted-foreground">
            {services.length}
          </Badge>
        </div>
      </div>
      <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={handleDragEnd}>
        <SortableContext items={ids} strategy={rectSortingStrategy}>
          <div
            className={cn(
              "service-launcher-grid",
              groupedColumns && "service-group-grid",
              "grid min-w-0 gap-3",
            )}
            data-service-columns={groupedColumns}
            style={groupedColumns
              ? ({ "--service-group-columns": groupedColumns } as CSSProperties)
              : undefined}
          >
            {services.map((service) => (
              <SortableServiceTile
                key={service.id}
                service={service}
                editMode={editMode}
                sortable={sortable}
                onEdit={onEdit}
                onDelete={onDelete}
                onOpen={onOpen}
              />
            ))}
          </div>
        </SortableContext>
      </DndContext>
    </section>
  );
}

type SortableServiceTileProps = {
  service: ServiceItem;
  editMode: boolean;
  sortable: boolean;
  onEdit?: (service: ServiceItem) => void;
  onDelete?: (service: ServiceItem) => void;
  onOpen?: (service: ServiceItem) => void;
};

function SortableServiceTile({
  service,
  editMode,
  sortable,
  onEdit,
  onDelete,
  onOpen,
}: SortableServiceTileProps) {
  const {
    attributes,
    listeners,
    setActivatorNodeRef,
    setNodeRef,
    transform,
    transition,
    isDragging,
  } = useSortable({ id: service.id, disabled: !sortable });
  const style = {
    transform: CSS.Transform.toString(transform),
    transition,
    opacity: isDragging ? 0.55 : undefined,
    zIndex: isDragging ? 20 : undefined,
  } as CSSProperties;

  return (
    <div ref={setNodeRef} style={style} className="relative min-w-0 touch-manipulation">
      <ServiceTile
        service={service}
        editMode={editMode}
        dragEnabled={sortable}
        dragHandleRef={setActivatorNodeRef}
        dragHandleProps={{ ...attributes, ...listeners }}
        onEdit={onEdit}
        onDelete={onDelete}
        onOpen={onOpen}
      />
    </div>
  );
}
