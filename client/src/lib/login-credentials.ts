import type { LocalCredentials } from "@/api/types";

export function readLocalCredentials(formData: FormData): LocalCredentials {
  return {
    username: String(formData.get("username") ?? "").trim(),
    password: String(formData.get("password") ?? ""),
  };
}
