import type {
  AppConfig,
  AuthSession,
  BackupResult,
  BookmarkImportRequest,
  BookmarkImportResult,
  DashboardLayout,
  DashboardSettings,
  DashboardTarget,
  DashboardView,
  LocalCredentials,
  ServiceItem,
  ServiceItemRequest,
  SetupStatus,
} from "./types";

export class ApiError extends Error {
  constructor(public readonly status: number, message = `Request failed with ${status}`) {
    super(message);
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, {
    credentials: "include",
    ...init,
  });
  if (!response.ok) {
    let message: string | undefined;
    try {
      const problem = await response.json() as { detail?: unknown; title?: unknown };
      message = typeof problem.detail === "string"
        ? problem.detail
        : typeof problem.title === "string"
          ? problem.title
          : undefined;
    } catch {
      // Some reverse proxies return an empty or non-JSON error body.
    }
    throw new ApiError(response.status, message);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return response.json() as Promise<T>;
}

function dashboardBase(target: DashboardTarget) {
  return target === "default" ? "/api/admin/dashboard" : "/api/dashboard";
}

function sendJson<T>(path: string, method: "POST" | "PUT", body?: unknown) {
  return request<T>(path, {
    method,
    headers: body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
}

export function getAppConfig() {
  return request<AppConfig>("/api/config");
}

export function getSetupStatus() {
  return request<SetupStatus>("/api/setup/status");
}

export function createInitialAdministrator(credentials: LocalCredentials) {
  return sendJson<void>("/api/setup", "POST", credentials);
}

export function getAuthSession() {
  return request<AuthSession>("/api/auth/me");
}

export function getAuthLoginUrl(provider: string) {
  return `/api/auth/login/${provider}`;
}

export function loginLocalAdministrator(credentials: LocalCredentials) {
  return sendJson<void>("/api/auth/local/login", "POST", credentials);
}

export function getAuthLogoutUrl() {
  return "/api/auth/logout";
}

export function getDashboard(target: DashboardTarget) {
  return request<DashboardView>(dashboardBase(target));
}

export function updateDashboardSettings(target: DashboardTarget, settings: DashboardSettings) {
  return sendJson<DashboardSettings>(`${dashboardBase(target)}/settings`, "PUT", settings);
}

export function updateDashboardLayout(target: DashboardTarget, layout: DashboardLayout) {
  return sendJson<DashboardLayout>(`${dashboardBase(target)}/layout`, "PUT", layout);
}

export function createService(target: DashboardTarget, service: ServiceItemRequest) {
  return sendJson<ServiceItem>(`${dashboardBase(target)}/services`, "POST", service);
}

export function updateService(target: DashboardTarget, id: string, service: ServiceItemRequest) {
  return sendJson<ServiceItem>(
    `${dashboardBase(target)}/services/${encodeURIComponent(id)}`,
    "PUT",
    service,
  );
}

export function deleteService(target: DashboardTarget, id: string) {
  return request<void>(`${dashboardBase(target)}/services/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
}

export function importBookmarks(target: DashboardTarget, bookmarks: BookmarkImportRequest) {
  return sendJson<BookmarkImportResult>(
    `${dashboardBase(target)}/bookmarks/import`,
    "POST",
    bookmarks,
  );
}

export function getBookmarkExportUrl(target: DashboardTarget) {
  return `${dashboardBase(target)}/bookmarks/export`;
}

export function resetPersonalDashboard() {
  return sendJson<void>("/api/dashboard/reset", "POST");
}

export function createS3Backup() {
  return sendJson<BackupResult>("/api/admin/dashboard/backup", "POST");
}
