import { SearchIcon } from "lucide-react";
import { Input } from "@/components/ui/input";
import { useI18n } from "@/i18n";

type SearchBoxProps = {
  value: string;
  onChange: (value: string) => void;
};

export function SearchBox({ value, onChange }: SearchBoxProps) {
  const { t } = useI18n();

  return (
    <label className="relative block w-full min-w-0">
      <span className="sr-only">{t("search.label")}</span>
      <SearchIcon className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
      <Input
        value={value}
        onChange={(event) => onChange(event.target.value)}
        placeholder={t("search.placeholder")}
        className="min-w-0 pl-9 shadow-none"
      />
    </label>
  );
}
