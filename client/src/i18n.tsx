import { createContext, type ReactNode, useCallback, useContext, useMemo } from "react";

const english = {
  "action.add": "Add",
  "action.cancel": "Cancel",
  "action.close": "Close",
  "action.delete": "Delete",
  "action.deleting": "Deleting...",
  "action.done": "Done",
  "action.edit": "Edit",
  "action.backup": "Back up",
  "action.backingUp": "Backing up...",
  "action.export": "Export",
  "action.import": "Import",
  "action.importing": "Importing...",
  "action.reset": "Restore default",
  "action.resetting": "Restoring...",
  "action.saveService": "Save service",
  "action.saving": "Saving...",
  "app.allServices": "All Services",
  "app.backendUnavailable": "Backend unavailable",
  "app.editFailed": "Edit failed",
  "app.loadingServices": "Loading services",
  "app.noServicesFound": "No services found",
  "app.tryAnotherFilter": "Try another search term.",
  "auth.continueWith": "Continue with {provider}",
  "auth.administratorRole": "Administrator",
  "auth.identityLabel": "{name}, {role}",
  "auth.invalidCredentials": "The username or password is incorrect.",
  "auth.loginFailed": "Unable to log in. Check the server connection and try again.",
  "auth.localSignIn": "Administrator login",
  "auth.oauthDivider": "OAuth users",
  "auth.password": "Password",
  "auth.sessionExpired": "Your session expired. Log in again before editing.",
  "auth.signIn": "Log in",
  "auth.signInDescription": "Use the local administrator account, or continue as a regular user through OAuth.",
  "auth.signingIn": "Logging in...",
  "auth.signOut": "Sign out",
  "auth.signedInUser": "Signed-in user",
  "auth.tooManyAttempts": "Too many login attempts. Wait a minute and try again.",
  "auth.username": "Username",
  "auth.userRole": "User",
  "bookmark.file": "Bookmark file",
  "bookmark.fileHelp": "Use the browser bookmark manager export file.",
  "bookmark.importGroup": "Import group",
  "bookmark.importGroupHelp": "Optional. Leave blank to group imported services later.",
  "bookmark.importDescription": "Import an HTML bookmark export from Chrome, Edge, Firefox, or Safari.",
  "bookmark.importResult": "Imported {imported} services, skipped {skipped} links from identical groups.",
  "bookmark.importTitle": "Import browser bookmarks",
  "backup.success": "Backed up to {objectName}.",
  "delete.description": "Remove this service from the navigation dashboard.",
  "delete.descriptionNamed": "Remove {name} from the navigation dashboard.",
  "delete.title": "Delete service",
  "dashboard.defaultMode": "Default configuration",
  "dashboard.defaultModeDescription": "Changes here affect every user who has not created a personal configuration.",
  "dashboard.manageDefault": "Manage default",
  "dashboard.managePersonal": "Manage my dashboard",
  "dashboard.myDashboard": "My dashboard",
  "dashboard.personalEditDescription": "Your first saved change creates an independent personal configuration.",
  "editor.addTitle": "Add service",
  "editor.group": "Group",
  "editor.groupHelp": "Optional. Select an existing group or enter a new name.",
  "editor.groupPlaceholder": "Leave blank to group later",
  "editor.groupSuggestions": "Existing groups",
  "editor.description": "Description",
  "editor.descriptionHelp": "Optional. Add a short note shown on the service card.",
  "editor.editTitle": "Edit service",
  "editor.help": "Update the navigation card shown in the service library.",
  "editor.iconHelp": "Optional. Used only when no image is uploaded; if left blank, a short label is generated from the service name.",
  "editor.iconImage": "Icon image",
  "editor.iconImageHelp": "Optional. PNG, JPEG, WebP, or GIF up to 1 MB. The image is included in file and S3 backups.",
  "editor.iconText": "Icon text",
  "editor.name": "Name",
  "editor.tags": "Tags",
  "editor.tagsHelp": "Optional. Separate tags with commas.",
  "editor.url": "URL",
  "editor.urlHelp": "You can omit http:// for local IP addresses and hostnames.",
  "editor.removeIconImage": "Use text icon",
  "empty.addService": "Add service",
  "empty.description": "Your navigation library is empty.",
  "empty.importBookmarks": "Import bookmarks",
  "empty.title": "No services yet",
  "error.chooseBookmarkFile": "Choose a browser bookmark HTML file first.",
  "error.dashboardUnavailable": "Dashboard API is unavailable",
  "error.deleteService": "Unable to delete service",
  "error.importBookmarks": "Unable to import bookmarks",
  "error.resetDashboard": "Unable to restore the default configuration",
  "error.iconFileSize": "The icon image must be 1 MB or smaller.",
  "error.iconFileType": "Choose a PNG, JPEG, WebP, or GIF image.",
  "error.iconRead": "Unable to read the icon image.",
  "error.createBackup": "Unable to create S3 backup",
  "error.saveSettings": "Unable to save site name",
  "error.saveLayout": "Unable to save service order",
  "error.saveService": "Unable to save service",
  "reset.description": "This deletes your personal configuration. You will immediately use the latest default configuration.",
  "reset.success": "Your personal configuration was removed. You are using the default configuration again.",
  "reset.title": "Restore default configuration?",
  "search.label": "Search services",
  "search.placeholder": "Search services, tags, or descriptions",
  "service.deleteNamed": "Delete {name}",
  "service.editNamed": "Edit {name}",
  "service.openNamed": "Open {name}",
  "serviceView.clearSearchToReorder": "Clear the search to reorder services.",
  "serviceView.controls": "Service view controls",
  "serviceView.custom": "Custom",
  "serviceView.groupServices": "Group services",
  "serviceView.name": "Name",
  "serviceView.recent": "Recent",
  "serviceView.reorderGroup": "Reorder {name} group",
  "serviceView.reorderService": "Reorder {name}",
  "serviceView.sortBy": "Sort",
  "serviceView.ungrouped": "Ungrouped",
  "setup.confirmPassword": "Confirm password",
  "setup.create": "Create administrator",
  "setup.creating": "Creating administrator...",
  "setup.description": "Create the single local administrator account. Only this account can manage the default configuration; Authentik and other OAuth users remain regular users.",
  "setup.failed": "Unable to create the administrator. Check the fields and try again.",
  "setup.passwordHelp": "Use 12 to 128 characters. Store this password securely.",
  "setup.passwordMismatch": "The passwords do not match.",
  "setup.title": "Set up Hopage",
  "settings.description": "This name is used in the page header, sidebar, and browser tab.",
  "settings.editSiteName": "Edit site name",
  "settings.save": "Save name",
  "settings.siteName": "Site name",
  "settings.siteNameHelp": "Use a short name that is easy to recognize in a browser tab.",
  "settings.title": "Site settings",
  "sidebar.allServices": "All services",
  "sidebar.groups": "Groups",
  "sidebar.description": "Displays the mobile sidebar.",
  "sidebar.onlineCount": "{online}/{total} online",
  "sidebar.serviceLibrary": "Service library",
  "sidebar.title": "Sidebar",
  "sidebar.toggle": "Toggle Sidebar",
  "statusValue.error": "Unavailable",
  "statusValue.unknown": "Not checked",
  "statusValue.online": "Online",
  "theme.switchDark": "Switch to dark mode",
  "theme.switchLight": "Switch to light mode",
} as const;

export type TranslationKey = keyof typeof english;
type TranslationValues = Record<string, string | number>;
type Translator = (key: TranslationKey, values?: TranslationValues) => string;

type I18nContextValue = {
  statusLabel: (status: string) => string;
  t: Translator;
};

const I18nContext = createContext<I18nContextValue | null>(null);

function formatMessage(message: string, values?: TranslationValues) {
  if (!values) return message;

  return message.replace(/\{(\w+)\}/g, (placeholder, key: string) => {
    const value = values[key];
    return value === undefined ? placeholder : String(value);
  });
}

export function LanguageProvider({ children }: { children: ReactNode }) {
  const t = useCallback<Translator>((key, values) => {
    return formatMessage(english[key], values);
  }, []);

  const statusLabel = useCallback((status: string) => {
    if (status === "online") return t("statusValue.online");
    if (status === "error") return t("statusValue.error");
    if (status === "unknown") return t("statusValue.unknown");
    return status;
  }, [t]);

  const value = useMemo<I18nContextValue>(() => ({
    statusLabel,
    t,
  }), [statusLabel, t]);

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export function useI18n() {
  const context = useContext(I18nContext);
  if (!context) throw new Error("useI18n must be used within a LanguageProvider");
  return context;
}
