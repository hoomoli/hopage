import type { AuthSession } from "@/api/types";

export function canEditSiteTitle(session: AuthSession | null) {
  return session?.authenticated === true && session.isAdmin;
}
