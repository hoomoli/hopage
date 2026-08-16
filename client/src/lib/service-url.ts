export function normalizeServiceUrl(value: string) {
  const normalized = value.trim();
  return /^https?:\/\//i.test(normalized) ? normalized : `http://${normalized}`;
}
