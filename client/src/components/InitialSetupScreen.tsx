import { ShieldCheckIcon } from "lucide-react";
import { type FormEvent, useState } from "react";
import { ApiError, createInitialAdministrator } from "@/api/dashboard";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription } from "@/components/ui/card";
import {
  Field,
  FieldDescription,
  FieldGroup,
  FieldLabel,
  RequiredMark,
} from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { ThemeToggle } from "@/components/ThemeToggle";
import { useI18n } from "@/i18n";

export function InitialSetupScreen() {
  const { t } = useI18n();
  const [username, setUsername] = useState("admin");
  const [password, setPassword] = useState("");
  const [confirmation, setConfirmation] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorKey, setErrorKey] = useState<"setup.passwordMismatch" | "setup.failed" | null>(null);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (password !== confirmation) {
      setErrorKey("setup.passwordMismatch");
      return;
    }

    setIsSubmitting(true);
    setErrorKey(null);
    try {
      await createInitialAdministrator({ username: username.trim(), password });
      window.location.replace("/");
    } catch (requestError: unknown) {
      if (requestError instanceof ApiError && requestError.status === 409) {
        window.location.replace("/");
        return;
      }
      setErrorKey("setup.failed");
    } finally {
      setIsSubmitting(false);
    }
  }

  return (
    <main className="app-canvas flex min-h-svh items-center justify-center px-4 py-8 text-foreground">
      <div className="w-full max-w-md">
        <div className="mb-3 flex justify-end gap-2">
          <ThemeToggle />
        </div>
        <Card className="glass-window py-6">
          <CardContent>
            <div className="mb-6 flex size-11 items-center justify-center rounded-xl bg-primary/10 text-primary">
              <ShieldCheckIcon className="size-6" />
            </div>
            <h1 className="font-heading text-xl leading-snug font-medium">{t("setup.title")}</h1>
            <CardDescription className="mt-2 leading-relaxed">
              {t("setup.description")}
            </CardDescription>
          </CardContent>
          <CardContent>
            <form className="grid gap-5" onSubmit={handleSubmit}>
              <FieldGroup>
                <Field>
                  <FieldLabel htmlFor="setup-username">
                    {t("auth.username")}
                    <RequiredMark />
                  </FieldLabel>
                  <Input
                    id="setup-username"
                    name="username"
                    autoComplete="username"
                    minLength={3}
                    maxLength={64}
                    required
                    value={username}
                    onChange={(event) => setUsername(event.currentTarget.value)}
                  />
                </Field>
                <Field>
                  <FieldLabel htmlFor="setup-password">
                    {t("auth.password")}
                    <RequiredMark />
                  </FieldLabel>
                  <Input
                    id="setup-password"
                    name="password"
                    type="password"
                    autoComplete="new-password"
                    aria-describedby="setup-password-help"
                    minLength={12}
                    maxLength={128}
                    required
                    value={password}
                    onChange={(event) => setPassword(event.currentTarget.value)}
                  />
                  <FieldDescription id="setup-password-help">{t("setup.passwordHelp")}</FieldDescription>
                </Field>
                <Field>
                  <FieldLabel htmlFor="setup-password-confirmation">
                    {t("setup.confirmPassword")}
                    <RequiredMark />
                  </FieldLabel>
                  <Input
                    id="setup-password-confirmation"
                    name="password-confirmation"
                    type="password"
                    autoComplete="new-password"
                    minLength={12}
                    maxLength={128}
                    required
                    value={confirmation}
                    onChange={(event) => setConfirmation(event.currentTarget.value)}
                  />
                </Field>
              </FieldGroup>
              {errorKey ? (
                <Alert variant="destructive">
                  <AlertDescription>{t(errorKey)}</AlertDescription>
                </Alert>
              ) : null}
              <Button type="submit" disabled={isSubmitting}>
                {isSubmitting ? t("setup.creating") : t("setup.create")}
              </Button>
            </form>
          </CardContent>
        </Card>
      </div>
    </main>
  );
}
