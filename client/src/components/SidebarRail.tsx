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
  sortableKeyboardCoordinates,
  useSortable,
  verticalListSortingStrategy,
} from "@dnd-kit/sortable";
import { CSS } from "@dnd-kit/utilities";
import { FolderClosedIcon, GaugeIcon, GripVerticalIcon, LayoutGridIcon, PencilIcon } from "lucide-react";
import type { CSSProperties } from "react";
import type { ServiceItem } from "@/api/types";
import { ThemeToggle } from "@/components/ThemeToggle";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/i18n";
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuBadge,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarSeparator,
  useSidebar,
} from "@/components/ui/sidebar";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";

export type SidebarServiceGroup = {
  name: string;
  count: number;
};

type SidebarRailProps = {
  title: string;
  groups: SidebarServiceGroup[];
  selectedGroup: string | null;
  onSelect: (group: string | null) => void;
  services: ServiceItem[];
  canEditTitle: boolean;
  groupDragEnabled: boolean;
  onEditTitle: () => void;
  onReorderGroups: (groups: string[]) => void;
};

export function SidebarRail({
  title,
  groups,
  selectedGroup,
  onSelect,
  services,
  canEditTitle,
  groupDragEnabled,
  onEditTitle,
  onReorderGroups,
}: SidebarRailProps) {
  const { t } = useI18n();
  const { isMobile, setOpenMobile } = useSidebar();
  const online = services.filter((service) => service.status === "online").length;
  const onlineLabel = t("sidebar.onlineCount", { online, total: services.length });
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 6 } }),
    useSensor(TouchSensor, { activationConstraint: { delay: 180, tolerance: 8 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );
  const groupIds = groups.map((group) => groupId(group.name));

  function selectGroup(group: string | null) {
    onSelect(group);
    if (isMobile) setOpenMobile(false);
  }

  function editTitle() {
    if (isMobile) setOpenMobile(false);
    onEditTitle();
  }

  function handleGroupDragEnd(event: DragEndEvent) {
    if (!groupDragEnabled || !event.over || event.active.id === event.over.id) return;
    const oldIndex = groupIds.indexOf(String(event.active.id));
    const newIndex = groupIds.indexOf(String(event.over.id));
    if (oldIndex < 0 || newIndex < 0) return;
    onReorderGroups(arrayMove(groups, oldIndex, newIndex).map((group) => group.name));
  }

  return (
    <Sidebar className="glass-sidebar">
      <SidebarHeader className="p-3">
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton
              asChild
              size="lg"
              tooltip={title}
              className="group/site-title relative h-12 overflow-visible p-1.5 hover:bg-transparent"
            >
              <div>
                <div className="flex aspect-square size-8 items-center justify-center rounded-[10px] border border-white/25 bg-sidebar-primary text-sidebar-primary-foreground shadow-[0_5px_14px_rgba(0,122,255,.24),inset_0_1px_0_rgba(255,255,255,.4)]">
                  <GaugeIcon />
                </div>
                <div className="grid min-w-0 flex-1 text-left text-sm leading-tight group-data-[collapsible=icon]:hidden">
                  <span className="truncate font-semibold">{title}</span>
                  <span className="truncate text-[11px] text-sidebar-foreground/55">
                    {t("sidebar.serviceLibrary")}
                  </span>
                </div>
                {canEditTitle ? (
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        type="button"
                        variant="ghost"
                        size="icon-sm"
                        aria-label={t("settings.editSiteName")}
                        className={isMobile
                          ? "ml-auto size-11 text-sidebar-foreground/65"
                          : "ml-auto size-7 text-sidebar-foreground/65 opacity-0 group-hover/site-title:opacity-100 group-focus-within/site-title:opacity-100 focus-visible:opacity-100 group-data-[collapsible=icon]:absolute group-data-[collapsible=icon]:-right-2 group-data-[collapsible=icon]:-bottom-2"}
                        onClick={editTitle}
                      >
                        <PencilIcon className="size-3.5" />
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent side="right">{t("settings.editSiteName")}</TooltipContent>
                  </Tooltip>
                ) : null}
              </div>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarSeparator className="mx-3" />
      <SidebarContent>
        <SidebarGroup>
          <SidebarGroupLabel>{t("sidebar.groups")}</SidebarGroupLabel>
          <SidebarGroupContent>
            <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={handleGroupDragEnd}>
              <SidebarMenu>
                <SidebarMenuItem>
                  <SidebarMenuButton
                    tooltip={t("sidebar.allServices")}
                    isActive={selectedGroup === null}
                    onClick={() => selectGroup(null)}
                  >
                    <LayoutGridIcon />
                    <span>{t("sidebar.allServices")}</span>
                  </SidebarMenuButton>
                  <SidebarMenuBadge>{services.length}</SidebarMenuBadge>
                </SidebarMenuItem>
                <SortableContext items={groupIds} strategy={verticalListSortingStrategy}>
                  {groups.map((group) => (
                    <SortableSidebarGroup
                      key={group.name}
                      group={group}
                      selected={selectedGroup === group.name}
                      dragEnabled={groupDragEnabled}
                      isMobile={isMobile}
                      onSelect={() => selectGroup(group.name)}
                    />
                  ))}
                </SortableContext>
              </SidebarMenu>
            </DndContext>
          </SidebarGroupContent>
        </SidebarGroup>
      </SidebarContent>
      <SidebarFooter className="p-3">
        <div className="mb-2 flex items-center gap-2 group-data-[collapsible=icon]:flex-col">
          <ThemeToggle />
        </div>
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton asChild tooltip={onlineLabel} className="h-9 cursor-default text-xs hover:bg-transparent">
              <div>
                <span className="size-2 rounded-full bg-success" />
                <span>{onlineLabel}</span>
              </div>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarFooter>
    </Sidebar>
  );
}

type SortableSidebarGroupProps = {
  group: SidebarServiceGroup;
  selected: boolean;
  dragEnabled: boolean;
  isMobile: boolean;
  onSelect: () => void;
};

function SortableSidebarGroup({
  group,
  selected,
  dragEnabled,
  isMobile,
  onSelect,
}: SortableSidebarGroupProps) {
  const { t } = useI18n();
  const {
    attributes,
    listeners,
    setActivatorNodeRef,
    setNodeRef,
    transform,
    transition,
    isDragging,
  } = useSortable({ id: groupId(group.name), disabled: !dragEnabled });
  const style = {
    transform: CSS.Transform.toString(transform),
    transition,
    opacity: isDragging ? 0.55 : undefined,
    zIndex: isDragging ? 20 : undefined,
  } as CSSProperties;

  return (
    <SidebarMenuItem ref={setNodeRef} style={style}>
      <SidebarMenuButton
        tooltip={group.name}
        isActive={selected}
        className={dragEnabled ? (isMobile ? "h-11 pr-20" : "pr-16") : undefined}
        onClick={onSelect}
      >
        <FolderClosedIcon />
        <span>{group.name}</span>
      </SidebarMenuButton>
      <SidebarMenuBadge className={dragEnabled ? "right-9" : undefined}>{group.count}</SidebarMenuBadge>
      {dragEnabled ? (
        <Button
          ref={setActivatorNodeRef}
          type="button"
          variant="ghost"
          size="icon-sm"
          className={isMobile
            ? "absolute top-0 right-0 size-11 cursor-grab active:cursor-grabbing"
            : "absolute top-0 right-0 cursor-grab active:cursor-grabbing group-data-[collapsible=icon]:hidden"}
          aria-label={t("serviceView.reorderGroup", { name: group.name })}
          {...attributes}
          {...listeners}
        >
          <GripVerticalIcon />
        </Button>
      ) : null}
    </SidebarMenuItem>
  );
}

function groupId(name: string) {
  return `sidebar-group:${name}`;
}
