import { FileUpIcon, PlusIcon, Rows3Icon } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/i18n";

type EmptyLibraryStateProps = {
  isEditMode: boolean;
  canEdit: boolean;
  onAdd: () => void;
  onImport: () => void;
  onEnableEdit: () => void;
};

export function EmptyLibraryState({
  isEditMode,
  canEdit,
  onAdd,
  onImport,
  onEnableEdit,
}: EmptyLibraryStateProps) {
  const { t } = useI18n();

  return (
    <section className="glass-card max-w-full overflow-hidden rounded-[14px] border">
      <div className="grid gap-5 p-5 sm:p-6 lg:grid-cols-[1fr_auto] lg:items-center">
        <div className="min-w-0">
          <div className="mb-4 flex size-10 items-center justify-center rounded-[11px] border border-white/30 bg-primary text-primary-foreground shadow-[0_6px_16px_rgba(0,122,255,.2),inset_0_1px_0_rgba(255,255,255,.35)]">
            <Rows3Icon />
          </div>
          <h2 className="text-lg font-semibold sm:text-xl">{t("empty.title")}</h2>
          <p className="mt-1.5 text-sm text-muted-foreground">{t("empty.description")}</p>
        </div>
        {canEdit ? (
          <div className="flex flex-wrap gap-2 lg:justify-end">
            <Button onClick={isEditMode ? onAdd : onEnableEdit}>
              <PlusIcon data-icon="inline-start" />
              {t("empty.addService")}
            </Button>
            <Button variant="outline" onClick={isEditMode ? onImport : onEnableEdit}>
              <FileUpIcon data-icon="inline-start" />
              {t("empty.importBookmarks")}
            </Button>
          </div>
        ) : null}
      </div>
    </section>
  );
}
