export type ServiceSortMode = "custom" | "name" | "recent";

export type ServiceLayoutItem = {
  id: string;
  name: string;
  group: string;
};

export type ServiceGroup<T extends ServiceLayoutItem> = {
  key: string;
  services: T[];
};

export type ServiceGroupSummary = {
  name: string;
  count: number;
};

export type RecentServiceUse = Record<string, number>;

const nameCollator = new Intl.Collator(undefined, {
  numeric: true,
  sensitivity: "base",
});

export function normalizeGroupOrder<T extends ServiceLayoutItem>(
  services: readonly T[],
  storedOrder: readonly string[],
) {
  const current = Array.from(new Set(services.map((service) => service.group)));
  const currentSet = new Set(current);
  const normalized = Array.from(new Set(storedOrder.filter((group) => currentSet.has(group))));
  for (const group of current) {
    if (!normalized.includes(group)) normalized.push(group);
  }
  return normalized;
}

export function buildGroupSummaries<T extends ServiceLayoutItem>(
  services: readonly T[],
  storedGroupOrder: readonly string[],
): ServiceGroupSummary[] {
  const counts = new Map<string, number>();
  for (const service of services) {
    if (!service.group) continue;
    counts.set(service.group, (counts.get(service.group) ?? 0) + 1);
  }
  return normalizeGroupOrder(services, storedGroupOrder)
    .filter(Boolean)
    .map((name) => ({ name, count: counts.get(name) ?? 0 }));
}

export function mergeVisibleGroupOrder(
  completeOrder: readonly string[],
  reorderedVisibleGroups: readonly string[],
) {
  const visibleGroups = completeOrder.filter(Boolean);
  const reorderedSet = new Set(reorderedVisibleGroups);
  if (reorderedSet.size !== reorderedVisibleGroups.length ||
      reorderedVisibleGroups.some((group) => !visibleGroups.includes(group)) ||
      visibleGroups.length !== reorderedVisibleGroups.length) {
    throw new Error("Visible group order must contain each visible group exactly once.");
  }

  const reordered = reorderedVisibleGroups[Symbol.iterator]();
  return completeOrder.map((group) => group ? reordered.next().value as string : group);
}

export function sortServices<T extends ServiceLayoutItem>(
  services: readonly T[],
  mode: ServiceSortMode,
  recentUse: RecentServiceUse,
) {
  if (mode === "custom") return [...services];
  return [...services].sort((left, right) => {
    if (mode === "recent") {
      const leftUsed = recentUse[left.id];
      const rightUsed = recentUse[right.id];
      if (leftUsed !== undefined || rightUsed !== undefined) {
        if (leftUsed === undefined) return 1;
        if (rightUsed === undefined) return -1;
        if (leftUsed !== rightUsed) return rightUsed - leftUsed;
      }
    }
    return nameCollator.compare(left.name, right.name) || left.id.localeCompare(right.id);
  });
}

export function buildServiceGroups<T extends ServiceLayoutItem>(
  services: readonly T[],
  storedGroupOrder: readonly string[],
  mode: ServiceSortMode,
  recentUse: RecentServiceUse,
): ServiceGroup<T>[] {
  return normalizeGroupOrder(services, storedGroupOrder).map((key) => ({
    key,
    services: sortServices(
      services.filter((service) => service.group === key),
      mode,
      recentUse,
    ),
  }));
}

export function mergeVisibleServiceOrder(
  completeOrder: readonly string[],
  reorderedVisibleIds: readonly string[],
) {
  const visible = new Set(reorderedVisibleIds);
  if (visible.size !== reorderedVisibleIds.length ||
      reorderedVisibleIds.some((id) => !completeOrder.includes(id)) ||
      completeOrder.filter((id) => visible.has(id)).length !== reorderedVisibleIds.length) {
    throw new Error("Visible service order must contain each visible service exactly once.");
  }
  const reordered = reorderedVisibleIds[Symbol.iterator]();
  return completeOrder.map((id) => visible.has(id) ? reordered.next().value as string : id);
}

export function deriveCustomServiceOrder<T extends ServiceLayoutItem>(
  services: readonly T[],
  grouped: boolean,
  mode: ServiceSortMode,
  recentUse: RecentServiceUse,
  storedGroupOrder: readonly string[],
) {
  if (mode === "custom") return services.map((service) => service.id);
  if (!grouped) {
    return sortServices(services, mode, recentUse).map((service) => service.id);
  }

  let completeOrder = services.map((service) => service.id);
  for (const group of buildServiceGroups(services, storedGroupOrder, mode, recentUse)) {
    completeOrder = mergeVisibleServiceOrder(
      completeOrder,
      group.services.map((service) => service.id),
    );
  }
  return completeOrder;
}
