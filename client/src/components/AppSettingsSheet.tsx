import { type FormEvent, useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import {
  Field,
  FieldDescription,
  FieldGroup,
  FieldLabel,
  RequiredMark,
} from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { useI18n } from "@/i18n";

type AppSettingsSheetProps = {
  open: boolean;
  title: string;
  isSaving: boolean;
  error: string | null;
  onOpenChange: (open: boolean) => void;
  onSave: (title: string) => Promise<void>;
};

export function AppSettingsSheet({
  open,
  title,
  isSaving,
  error,
  onOpenChange,
  onSave,
}: AppSettingsSheetProps) {
  const { t } = useI18n();
  const [value, setValue] = useState(title);

  useEffect(() => {
    if (open) setValue(title);
  }, [open, title]);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    await onSave(value.trim());
  }

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent className="w-[92vw] overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>{t("settings.title")}</SheetTitle>
          <SheetDescription>{t("settings.description")}</SheetDescription>
        </SheetHeader>
        <form className="flex flex-1 flex-col gap-4" onSubmit={handleSubmit}>
          <FieldGroup className="px-4">
            <Field>
              <FieldLabel htmlFor="dashboard-title">
                {t("settings.siteName")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="dashboard-title"
                required
                maxLength={80}
                autoComplete="off"
                value={value}
                onChange={(event) => setValue(event.target.value)}
              />
              <FieldDescription>{t("settings.siteNameHelp")}</FieldDescription>
            </Field>
          </FieldGroup>
          {error ? <p className="px-4 text-sm text-destructive">{error}</p> : null}
          <SheetFooter>
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              {t("action.cancel")}
            </Button>
            <Button type="submit" disabled={isSaving || value.trim().length === 0}>
              {isSaving ? t("action.saving") : t("settings.save")}
            </Button>
          </SheetFooter>
        </form>
      </SheetContent>
    </Sheet>
  );
}
