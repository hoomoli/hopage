import {
  type ChangeEvent,
  type FocusEvent,
  type FormEvent,
  type PointerEvent,
  useEffect,
  useState,
} from "react";
import type { ServiceItem, ServiceItemRequest } from "@/api/types";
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
import { Textarea } from "@/components/ui/textarea";
import { useI18n } from "@/i18n";
import { getServiceIconText } from "@/lib/service-icon";
import { normalizeServiceUrl } from "@/lib/service-url";

type ServiceEditorSheetProps = {
  open: boolean;
  service: ServiceItem | null;
  isSaving: boolean;
  error: string | null;
  groupSuggestions: readonly string[];
  onOpenChange: (open: boolean) => void;
  onSave: (service: ServiceItemRequest) => Promise<void>;
};

const maxIconBytes = 1024 * 1024;
const allowedIconTypes = new Set(["image/png", "image/jpeg", "image/webp", "image/gif"]);

type ServiceFormState = Omit<ServiceItemRequest, "tags" | "iconDataUrl"> & {
  iconDataUrl: string | null;
  tagsText: string;
};

const emptyForm: ServiceFormState = {
  name: "",
  url: "",
  group: "",
  description: "",
  iconText: "",
  iconDataUrl: null,
  tagsText: "",
};

export function ServiceEditorSheet({
  open,
  service,
  isSaving,
  error,
  groupSuggestions,
  onOpenChange,
  onSave,
}: ServiceEditorSheetProps) {
  const { t } = useI18n();
  const [form, setForm] = useState(emptyForm);
  const [iconError, setIconError] = useState<string | null>(null);
  const [isReadingIcon, setIsReadingIcon] = useState(false);
  const [groupSuggestionsOpen, setGroupSuggestionsOpen] = useState(false);

  useEffect(() => {
    if (!open) return;

    setIconError(null);
    setIsReadingIcon(false);
    setGroupSuggestionsOpen(false);

    setForm(
      service
        ? {
            name: service.name,
            url: service.url,
            group: service.group,
            description: service.description,
            iconText: service.iconText,
            iconDataUrl: service.iconDataUrl ?? null,
            tagsText: service.tags.join(", "),
          }
        : emptyForm
    );
  }, [open, service]);

  function updateField(field: Exclude<keyof ServiceFormState, "iconDataUrl">, value: string) {
    setForm((current) => ({ ...current, [field]: value }));
  }

  function handleGroupBlur(event: FocusEvent<HTMLDivElement>) {
    if (!event.currentTarget.contains(event.relatedTarget)) {
      setGroupSuggestionsOpen(false);
    }
  }

  function handleGroupSuggestionPointerDown(
    event: PointerEvent<HTMLButtonElement>,
    suggestion: string,
  ) {
    event.preventDefault();
    updateField("group", suggestion);
  }

  async function handleIconFile(file: File | null) {
    setIconError(null);
    if (!file) return;

    if (!allowedIconTypes.has(file.type)) {
      setIconError(t("error.iconFileType"));
      return;
    }

    if (file.size > maxIconBytes) {
      setIconError(t("error.iconFileSize"));
      return;
    }

    setIsReadingIcon(true);
    try {
      const iconDataUrl = await readFileAsDataUrl(file);
      setForm((current) => ({ ...current, iconDataUrl }));
    } catch {
      setIconError(t("error.iconRead"));
    } finally {
      setIsReadingIcon(false);
    }
  }

  function handleIconInputChange(event: ChangeEvent<HTMLInputElement>) {
    const file = event.currentTarget.files?.[0] ?? null;
    // The file input is not saved state; clearing it lets the same file be selected again.
    event.currentTarget.value = "";
    void handleIconFile(file);
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    await onSave({
      name: form.name,
      url: normalizeServiceUrl(form.url),
      group: form.group.trim(),
      description: form.description,
      iconText: form.iconText,
      iconDataUrl: form.iconDataUrl,
      tags: form.tagsText
        .split(",")
        .map((tag) => tag.trim())
        .filter(Boolean),
    });
  }

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent className="w-[92vw] overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>{service ? t("editor.editTitle") : t("editor.addTitle")}</SheetTitle>
          <SheetDescription>
            {t("editor.help")}
          </SheetDescription>
        </SheetHeader>
        <form className="flex flex-1 flex-col gap-4" onSubmit={handleSubmit}>
          <FieldGroup className="px-4">
            <Field>
              <FieldLabel htmlFor="service-name">
                {t("editor.name")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="service-name"
                required
                maxLength={120}
                value={form.name}
                onChange={(event) => updateField("name", event.target.value)}
              />
            </Field>
            <Field>
              <FieldLabel htmlFor="service-url">
                {t("editor.url")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="service-url"
                required
                type="text"
                inputMode="url"
                maxLength={2048}
                value={form.url}
                placeholder="192.0.2.41:3000"
                onChange={(event) => updateField("url", event.target.value)}
              />
              <FieldDescription>{t("editor.urlHelp")}</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="service-group">{t("editor.group")}</FieldLabel>
              <div onBlur={handleGroupBlur}>
                <Input
                  id="service-group"
                  maxLength={120}
                  value={form.group}
                  placeholder={t("editor.groupPlaceholder")}
                  onFocus={() => setGroupSuggestionsOpen(true)}
                  onChange={(event) => updateField("group", event.target.value)}
                />
                {groupSuggestionsOpen && groupSuggestions.length > 0 ? (
                  <div
                    className="mt-2 flex flex-wrap gap-2"
                    role="group"
                    aria-label={t("editor.groupSuggestions")}
                  >
                    {groupSuggestions.map((suggestion) => (
                      <Button
                        key={suggestion}
                        type="button"
                        variant="outline"
                        size="sm"
                        onPointerDown={(event) => handleGroupSuggestionPointerDown(event, suggestion)}
                        onClick={() => updateField("group", suggestion)}
                      >
                        {suggestion}
                      </Button>
                    ))}
                  </div>
                ) : null}
              </div>
              <FieldDescription>{t("editor.groupHelp")}</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="service-icon">{t("editor.iconText")}</FieldLabel>
              <Input
                id="service-icon"
                maxLength={4}
                value={form.iconText}
                onChange={(event) => updateField("iconText", event.target.value)}
              />
              <FieldDescription>{t("editor.iconHelp")}</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="service-icon-file">{t("editor.iconImage")}</FieldLabel>
              <div className="flex items-center gap-3">
                <div className="flex aspect-square size-20 shrink-0 items-center justify-center overflow-hidden rounded-[16px] border bg-white text-base font-semibold text-slate-900 shadow-sm">
                  {form.iconDataUrl ? (
                    <img
                      src={form.iconDataUrl}
                      alt=""
                      className="size-full object-contain p-2 drop-shadow-sm"
                    />
                  ) : (
                    getServiceIconText(form.name, form.iconText)
                  )}
                </div>
                <div className="min-w-0 flex-1">
                  <Input
                    id="service-icon-file"
                    type="file"
                    accept="image/png,image/jpeg,image/webp,image/gif"
                    disabled={isReadingIcon || isSaving}
                    onChange={handleIconInputChange}
                  />
                  <FieldDescription className="mt-1.5">{t("editor.iconImageHelp")}</FieldDescription>
                </div>
              </div>
              {form.iconDataUrl ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  className="self-start"
                  disabled={isReadingIcon || isSaving}
                  onClick={() => setForm((current) => ({ ...current, iconDataUrl: null }))}
                >
                  {t("editor.removeIconImage")}
                </Button>
              ) : null}
              {iconError ? <p className="text-sm text-destructive">{iconError}</p> : null}
            </Field>
            <Field>
              <FieldLabel htmlFor="service-description">{t("editor.description")}</FieldLabel>
              <Textarea
                id="service-description"
                maxLength={1000}
                value={form.description}
                onChange={(event) => updateField("description", event.target.value)}
              />
              <FieldDescription>{t("editor.descriptionHelp")}</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="service-tags">{t("editor.tags")}</FieldLabel>
              <Input
                id="service-tags"
                maxLength={2079}
                value={form.tagsText}
                onChange={(event) => updateField("tagsText", event.target.value)}
              />
              <FieldDescription>{t("editor.tagsHelp")}</FieldDescription>
            </Field>
          </FieldGroup>
          {error ? <p className="px-4 text-sm text-destructive">{error}</p> : null}
          <SheetFooter>
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              {t("action.cancel")}
            </Button>
            <Button type="submit" disabled={isSaving || isReadingIcon}>
              {isSaving ? t("action.saving") : t("action.saveService")}
            </Button>
          </SheetFooter>
        </form>
      </SheetContent>
    </Sheet>
  );
}

function readFileAsDataUrl(file: File) {
  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.addEventListener("load", () => {
      if (typeof reader.result === "string") resolve(reader.result);
      else reject(new Error("Unable to read image."));
    });
    reader.addEventListener("error", () => reject(reader.error ?? new Error("Unable to read image.")));
    reader.readAsDataURL(file);
  });
}
