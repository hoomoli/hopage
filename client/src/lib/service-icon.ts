export function getServiceIconText(name: string, iconText: string) {
  const explicit = iconText.trim();
  if (explicit) return explicit.toUpperCase();

  const words = name.trim().split(/\s+/).filter(Boolean);
  if (words.length > 1) {
    return words
      .slice(0, 2)
      .map((word) => Array.from(word)[0] ?? "")
      .join("")
      .toUpperCase();
  }

  return Array.from(words[0] ?? "?").slice(0, 2).join("").toUpperCase();
}
