export type ServiceItem = {
  id: string;
  name: string;
  url: string;
  group: string;
  description: string;
  iconText: string;
  iconDataUrl?: string | null;
  status: string;
  tags: string[];
};

export type ServiceItemRequest = Omit<ServiceItem, "id" | "status">;

export type DashboardSettings = {
  title: string;
};

export type DashboardView = {
  source: "default" | "personal";
  settings: DashboardSettings;
  groupOrder: string[];
  services: ServiceItem[];
};

export type DashboardLayout = {
  serviceIds: string[];
  groupOrder: string[];
};

export type DashboardTarget = "personal" | "default";

export type BackupResult = {
  objectName: string;
  bytes: number;
};

export type BookmarkImportRequest = {
  content: string;
  group: string;
};

export type BookmarkImportResult = {
  imported: number;
  skipped: number;
};

export type AppConfig = {
  authProviders: string[];
  backupAvailable: boolean;
};

export type AuthSession = {
  authenticated: boolean;
  isAdmin: boolean;
  name: string | null;
};

export type SetupStatus = {
  setupRequired: boolean;
};

export type LocalCredentials = {
  username: string;
  password: string;
};
