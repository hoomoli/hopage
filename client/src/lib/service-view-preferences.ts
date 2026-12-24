export type ServiceSortMode = "custom" | "name" | "recent";

export type ServiceViewPreferences = {
  grouped: boolean;
  sortMode: ServiceSortMode;
};

type DashboardTarget = "personal" | "default";

type StorageLike = {
  getItem: (key: string) => string | null;
  setItem: (key: string, value: string) => void;
};

const maxRecentServices = 256;
const defaultPreferences: ServiceViewPreferences = {
  grouped: false,
  sortMode: "custom",
};

function viewKey(target: DashboardTarget) {
  return `hopage.service-view.${target}`;
}

function recentKey(target: DashboardTarget) {
  return `hopage.service-recent.${target}`;
}

function isSortMode(value: unknown): value is ServiceSortMode {
  return value === "custom" || value === "name" || value === "recent";
}

export function loadServiceViewPreferences(
  storage: StorageLike,
  target: DashboardTarget,
): ServiceViewPreferences {
  try {
    const parsed = JSON.parse(storage.getItem(viewKey(target)) ?? "null") as unknown;
    if (typeof parsed === "object" && parsed !== null &&
        "grouped" in parsed && typeof parsed.grouped === "boolean" &&
        "sortMode" in parsed && isSortMode(parsed.sortMode)) {
      return { grouped: parsed.grouped, sortMode: parsed.sortMode };
    }
  } catch {
    // Corrupt browser state must not block the dashboard.
  }
  return { ...defaultPreferences };
}

export function saveServiceViewPreferences(
  storage: StorageLike,
  target: DashboardTarget,
  preferences: ServiceViewPreferences,
) {
  storage.setItem(viewKey(target), JSON.stringify(preferences));
}

export function loadRecentServiceUse(storage: StorageLike, target: DashboardTarget) {
  try {
    const parsed = JSON.parse(storage.getItem(recentKey(target)) ?? "null") as unknown;
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) return {};
    return Object.fromEntries(
      Object.entries(parsed)
        .filter(([id, usedAt]) => id.length > 0 &&
          typeof usedAt === "number" &&
          Number.isFinite(usedAt) &&
          usedAt > 0)
        .sort((left, right) => (right[1] as number) - (left[1] as number))
        .slice(0, maxRecentServices),
    ) as Record<string, number>;
  } catch {
    return {};
  }
}

export function recordRecentServiceUse(
  storage: StorageLike,
  target: DashboardTarget,
  serviceId: string,
  usedAt = Date.now(),
) {
  const recent = loadRecentServiceUse(storage, target);
  recent[serviceId] = usedAt;
  const bounded = Object.fromEntries(
    Object.entries(recent)
      .sort((left, right) => right[1] - left[1])
      .slice(0, maxRecentServices),
  );
  storage.setItem(recentKey(target), JSON.stringify(bounded));
  return bounded;
}
