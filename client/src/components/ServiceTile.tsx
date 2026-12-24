import { Edit3Icon, GripVerticalIcon, Trash2Icon } from "lucide-react";
import type { ButtonHTMLAttributes, CSSProperties, Ref } from "react";
import type { ServiceItem } from "@/api/types";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardTitle } from "@/components/ui/card";
import { cn } from "@/lib/utils";
import { useI18n } from "@/i18n";
import { getServiceIconText } from "@/lib/service-icon";

type ServiceTileProps = {
  service: ServiceItem;
  editMode?: boolean;
  dragEnabled?: boolean;
  dragHandleRef?: Ref<HTMLButtonElement>;
  dragHandleProps?: ButtonHTMLAttributes<HTMLButtonElement>;
  onEdit?: (service: ServiceItem) => void;
  onDelete?: (service: ServiceItem) => void;
  onOpen?: (service: ServiceItem) => void;
};

const tileAccents = ["#397eea", "#7b61c9", "#21a675", "#e85f78", "#536fd6"];

export function ServiceTile({
  service,
  editMode = false,
  dragEnabled = false,
  dragHandleRef,
  dragHandleProps,
  onEdit,
  onDelete,
  onOpen,
}: ServiceTileProps) {
  const { statusLabel, t } = useI18n();
  const statusDot = getStatusDot(service.status);
  const tileStyle = { "--tile-accent": getTileAccent(service.group || service.name) } as CSSProperties;

  return (
    <div className="group/tile relative min-w-0">
      <a
        href={service.url}
        target="_blank"
        rel="noreferrer"
        aria-label={t("service.openNamed", { name: service.name })}
        onClick={() => onOpen?.(service)}
        className="block min-w-0 rounded-[16px] outline-none focus-visible:ring-4 focus-visible:ring-ring/30"
      >
        <Card
          style={tileStyle}
          className="service-tile min-h-0 min-w-0 gap-0! overflow-hidden py-0! transition-[transform,border-color,box-shadow] duration-180 ease-[cubic-bezier(.32,.72,0,1)] group-hover/tile:-translate-y-0.5 group-hover/tile:shadow-[0_14px_30px_rgba(15,40,52,.18)]"
        >
          <div
            className={cn(
              "service-tile-visual relative flex aspect-square w-full items-center justify-center overflow-hidden",
              service.iconDataUrl && "service-tile-visual-image"
            )}
          >
            {service.iconDataUrl ? (
              <img
                src={service.iconDataUrl}
                alt=""
                className="absolute inset-0 size-full object-contain p-[8%] drop-shadow-sm"
              />
            ) : (
              <span className="text-3xl font-bold tracking-tight text-white drop-shadow-sm">
                {getServiceIconText(service.name, service.iconText)}
              </span>
            )}
          </div>
          <CardContent className="service-tile-details flex h-[4.5rem] min-h-0 flex-col px-3 py-2.5">
            <div className="flex min-w-0 items-center justify-between gap-2">
              <CardTitle className="truncate text-[13px] font-semibold">{service.name}</CardTitle>
              <span
                className={cn("size-1.5 shrink-0 rounded-full", statusDot)}
                aria-label={statusLabel(service.status)}
              />
            </div>
            <CardDescription className="mt-1 line-clamp-2 break-words text-[10px] leading-3">
              {service.description}
            </CardDescription>
          </CardContent>
        </Card>
      </a>

      {editMode ? (
        <div className="service-tile-actions absolute top-2 right-2 z-10 flex items-center gap-1 rounded-[10px] border p-1 shadow-sm backdrop-blur-md">
          {dragEnabled ? (
            <Button
              ref={dragHandleRef}
              variant="ghost"
              size="icon-sm"
              className="cursor-grab active:cursor-grabbing"
              aria-label={t("serviceView.reorderService", { name: service.name })}
              {...dragHandleProps}
            >
              <GripVerticalIcon data-icon="inline-start" />
            </Button>
          ) : null}
          <Button
            variant="ghost"
            size="icon-sm"
            aria-label={t("service.editNamed", { name: service.name })}
            onClick={() => onEdit?.(service)}
          >
            <Edit3Icon data-icon="inline-start" />
          </Button>
          <Button
            variant="destructive"
            size="icon-sm"
            aria-label={t("service.deleteNamed", { name: service.name })}
            onClick={() => onDelete?.(service)}
          >
            <Trash2Icon data-icon="inline-start" />
          </Button>
        </div>
      ) : null}
    </div>
  );
}

function getStatusDot(status: string) {
  if (status === "online") return "bg-success";
  if (status === "error") return "bg-destructive";
  return "bg-muted-foreground";
}

function getTileAccent(seed: string) {
  let hash = 0;

  for (const character of seed) {
    hash = (hash * 31 + (character.codePointAt(0) ?? 0)) >>> 0;
  }

  return tileAccents[hash % tileAccents.length];
}
