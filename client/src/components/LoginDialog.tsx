import { LogInIcon, XIcon } from "lucide-react";
import {
  type FormEvent,
  type KeyboardEvent,
  type MouseEvent,
  useEffect,
  useRef,
  useState,
} from "react";
import { createPortal } from "react-dom";
import {
  ApiError,
  getAuthLoginUrl,
  loginLocalAdministrator,
} from "@/api/dashboard";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Field, FieldGroup, FieldLabel, RequiredMark } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { useI18n } from "@/i18n";
import { readLocalCredentials } from "@/lib/login-credentials";

type LoginDialogProps = {
  open: boolean;
  providers: string[];
  onOpenChange: (open: boolean) => void;
};

export function LoginDialog({ open, providers, onOpenChange }: LoginDialogProps) {
  const { t } = useI18n();
  const dialogRef = useRef<HTMLDivElement>(null);
  const restoreFocusRef = useRef<HTMLElement | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;

    restoreFocusRef.current = document.activeElement instanceof HTMLElement
      ? document.activeElement
      : null;
    dialogRef.current?.querySelector<HTMLInputElement>('input[name="username"]')?.focus();

    return () => {
      restoreFocusRef.current?.focus();
      restoreFocusRef.current = null;
    };
  }, [open]);

  function handleOpenChange(nextOpen: boolean) {
    if (!nextOpen) {
      setError(null);
    }
    onOpenChange(nextOpen);
  }

  function handleOverlayClick(event: MouseEvent<HTMLDivElement>) {
    if (event.target === event.currentTarget) {
      handleOpenChange(false);
    }
  }

  function handleDialogKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === "Escape") {
      event.preventDefault();
      handleOpenChange(false);
      return;
    }

    if (event.key !== "Tab") return;

    const focusableElements = Array.from(
      event.currentTarget.querySelectorAll<HTMLElement>(
        'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
      ),
    );
    const firstElement = focusableElements[0];
    const lastElement = focusableElements[focusableElements.length - 1];
    if (!firstElement || !lastElement) return;

    if (event.shiftKey && document.activeElement === firstElement) {
      event.preventDefault();
      lastElement.focus();
    } else if (!event.shiftKey && document.activeElement === lastElement) {
      event.preventDefault();
      firstElement.focus();
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const credentials = readLocalCredentials(new FormData(event.currentTarget));
    setIsSubmitting(true);
    setError(null);
    try {
      await loginLocalAdministrator(credentials);
      window.location.replace("/");
    } catch (requestError: unknown) {
      if (requestError instanceof ApiError && requestError.status === 401) {
        setError(t("auth.invalidCredentials"));
      } else if (requestError instanceof ApiError && requestError.status === 429) {
        setError(t("auth.tooManyAttempts"));
      } else {
        setError(t("auth.loginFailed"));
      }
    } finally {
      setIsSubmitting(false);
    }
  }

  if (!open) return null;

  // Keep this overlay in the ordinary DOM so injected password-manager UI remains interactive.
  return createPortal(
    <div
      data-slot="login-dialog-overlay"
      className="fixed inset-0 z-50 grid place-items-center p-4"
      onClick={handleOverlayClick}
    >
      <div
        ref={dialogRef}
        data-slot="login-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="login-dialog-title"
        aria-describedby="login-dialog-description"
        className="relative grid w-full max-w-sm gap-4 rounded-xl border bg-popover p-4 text-sm text-popover-foreground ring-1 ring-foreground/10 outline-none"
        onKeyDown={handleDialogKeyDown}
      >
        <div data-slot="dialog-header" className="flex flex-col gap-2">
          <h2 id="login-dialog-title" className="font-heading text-base leading-none font-medium">
            {t("auth.signIn")}
          </h2>
          <p id="login-dialog-description" className="text-sm text-muted-foreground">
            {t("auth.signInDescription")}
          </p>
        </div>
        <form className="grid gap-4" method="post" onSubmit={handleSubmit}>
          <FieldGroup>
            <Field>
              <FieldLabel htmlFor="login-username">
                {t("auth.username")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="login-username"
                name="username"
                autoComplete="username"
                maxLength={64}
                required
              />
            </Field>
            <Field>
              <FieldLabel htmlFor="login-password">
                {t("auth.password")}
                <RequiredMark />
              </FieldLabel>
              <Input
                id="login-password"
                name="password"
                type="password"
                autoComplete="current-password"
                maxLength={128}
                required
              />
            </Field>
          </FieldGroup>
          {error ? (
            <Alert variant="destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          ) : null}
          <Button type="submit" disabled={isSubmitting}>
            <LogInIcon data-icon="inline-start" />
            {isSubmitting ? t("auth.signingIn") : t("auth.localSignIn")}
          </Button>
        </form>
        {providers.length > 0 ? (
          <>
            <div className="flex items-center gap-3 text-xs text-muted-foreground">
              <span className="h-px flex-1 bg-border" />
              <span>{t("auth.oauthDivider")}</span>
              <span className="h-px flex-1 bg-border" />
            </div>
            <div className="grid gap-2">
              {providers.map((provider) => (
                <Button key={provider} variant="outline" asChild>
                  <a href={getAuthLoginUrl(provider)}>
                    <LogInIcon data-icon="inline-start" />
                    {t("auth.continueWith", { provider: getProviderLabel(provider) })}
                  </a>
                </Button>
              ))}
            </div>
          </>
        ) : null}
        <Button
          type="button"
          variant="ghost"
          className="absolute top-2 right-2"
          size="icon-sm"
          onClick={() => handleOpenChange(false)}
        >
          <XIcon />
          <span className="sr-only">{t("action.close")}</span>
        </Button>
      </div>
    </div>,
    document.body,
  );
}

function getProviderLabel(provider: string) {
  switch (provider.toLowerCase()) {
    case "authentik":
      return "Authentik";
    case "google":
      return "Google";
    case "github":
      return "GitHub";
    default:
      return provider;
  }
}
