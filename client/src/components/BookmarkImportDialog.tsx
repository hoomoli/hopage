import { type FormEvent, useRef, useState } from "react";
import type { BookmarkImportResult } from "@/api/types";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import {
  Field,
  FieldDescription,
  FieldGroup,
  FieldLabel,
  RequiredMark,
} from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { useI18n } from "@/i18n";

type BookmarkImportDialogProps = {
  open: boolean;
  isImporting: boolean;
  result: BookmarkImportResult | null;
  error: string | null;
  onOpenChange: (open: boolean) => void;
  onImport: (content: string, group: string) => Promise<void>;
};

export function BookmarkImportDialog({
  open,
  isImporting,
  result,
  error,
  onOpenChange,
  onImport,
}: BookmarkImportDialogProps) {
  const { t } = useI18n();
  const [group, setGroup] = useState("");
  const [fileName, setFileName] = useState("");
  const fileContent = useRef("");

  async function handleFileChange(file: File | null) {
    setFileName(file?.name ?? "");
    fileContent.current = file ? await file.text() : "";
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    await onImport(fileContent.current, group.trim());
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t("bookmark.importTitle")}</DialogTitle>
          <DialogDescription>
            {t("bookmark.importDescription")}
          </DialogDescription>
        </DialogHeader>
        <form className="flex flex-col gap-4" onSubmit={handleSubmit}>
          <FieldGroup>
            <Field>
              <FieldLabel htmlFor="bookmark-file">
                {t("bookmark.file")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="bookmark-file"
                required
                type="file"
                accept=".html,.htm,text/html"
                onChange={(event) => handleFileChange(event.target.files?.[0] ?? null)}
              />
              <FieldDescription>{fileName || t("bookmark.fileHelp")}</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="bookmark-group">{t("bookmark.importGroup")}</FieldLabel>
              <Input
                id="bookmark-group"
                value={group}
                placeholder={t("editor.groupPlaceholder")}
                onChange={(event) => setGroup(event.target.value)}
              />
              <FieldDescription>{t("bookmark.importGroupHelp")}</FieldDescription>
            </Field>
          </FieldGroup>
          {result ? (
            <p className="text-sm text-muted-foreground">
              {t("bookmark.importResult", { imported: result.imported, skipped: result.skipped })}
            </p>
          ) : null}
          {error ? <p className="text-sm text-destructive">{error}</p> : null}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              {t("action.close")}
            </Button>
            <Button type="submit" disabled={isImporting}>
              {isImporting ? t("action.importing") : t("action.import")}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
