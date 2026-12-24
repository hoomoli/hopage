import { Clock3Icon, ListTreeIcon, MoveIcon, SortAscIcon } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/i18n";
import type { ServiceSortMode } from "@/lib/service-layout";
import { cn } from "@/lib/utils";

type ServiceViewToolbarProps = {
  grouped: boolean;
  sortMode: ServiceSortMode;
  dragDisabledBySearch: boolean;
  onGroupedChange: (grouped: boolean) => void;
  onSortModeChange: (mode: ServiceSortMode) => void;
};

const sortOptions = [
  { mode: "custom", icon: MoveIcon, label: "serviceView.custom" },
  { mode: "name", icon: SortAscIcon, label: "serviceView.name" },
  { mode: "recent", icon: Clock3Icon, label: "serviceView.recent" },
] as const;

export function ServiceViewToolbar({
  grouped,
  sortMode,
  dragDisabledBySearch,
  onGroupedChange,
  onSortModeChange,
}: ServiceViewToolbarProps) {
  const { t } = useI18n();

  return (
    <section
      className="service-view-toolbar mb-4 flex min-w-0 flex-col gap-2 rounded-[14px] border p-2.5 sm:flex-row sm:items-center sm:justify-between"
      aria-label={t("serviceView.controls")}
    >
      <div className="flex min-w-0 items-center justify-between gap-3 px-1 sm:justify-start">
        <span className="flex items-center gap-2 text-xs font-medium">
          <ListTreeIcon className="size-4 text-muted-foreground" aria-hidden="true" />
          {t("serviceView.groupServices")}
        </span>
        <button
          type="button"
          role="switch"
          aria-checked={grouped}
          aria-label={t("serviceView.groupServices")}
          className={cn(
            "relative h-6 w-10 shrink-0 rounded-full border transition-colors outline-none focus-visible:ring-4 focus-visible:ring-ring/25",
            grouped ? "border-primary bg-primary" : "border-border bg-muted",
          )}
          onClick={() => onGroupedChange(!grouped)}
        >
          <span
            className={cn(
              "absolute top-0.5 left-0.5 size-4.5 rounded-full bg-white shadow-sm transition-transform",
              grouped && "translate-x-4",
            )}
          />
        </button>
      </div>

      <div className="flex min-w-0 items-center gap-2">
        <span className="shrink-0 px-1 text-xs font-medium text-muted-foreground">
          {t("serviceView.sortBy")}
        </span>
        <div className="grid min-w-0 flex-1 grid-cols-3 rounded-[10px] border bg-background/40 p-0.5 sm:flex sm:flex-none">
          {sortOptions.map(({ mode, icon: Icon, label }) => (
            <Button
              key={mode}
              type="button"
              variant="ghost"
              size="sm"
              aria-pressed={sortMode === mode}
              className={cn(
                "min-w-0 px-2 text-xs shadow-none",
                sortMode === mode && "bg-card text-foreground shadow-sm hover:bg-card",
              )}
              onClick={() => onSortModeChange(mode)}
            >
              <Icon data-icon="inline-start" />
              <span className="truncate">{t(label)}</span>
            </Button>
          ))}
        </div>
      </div>

      {dragDisabledBySearch ? (
        <p className="px-1 text-[11px] text-muted-foreground sm:basis-full sm:text-right">
          {t("serviceView.clearSearchToReorder")}
        </p>
      ) : null}
    </section>
  );
}
