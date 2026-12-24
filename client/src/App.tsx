import {
  AlertCircleIcon,
  CheckIcon,
  DownloadIcon,
  FileUpIcon,
  LogInIcon,
  LogOutIcon,
  PencilIcon,
  PlusIcon,
  RotateCcwIcon,
  ShieldCheckIcon,
  UserRoundIcon,
} from "lucide-react";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  ApiError,
  createS3Backup,
  createService,
  deleteService,
  getAppConfig,
  getAuthLogoutUrl,
  getAuthSession,
  getBookmarkExportUrl,
  getDashboard,
  getSetupStatus,
  importBookmarks,
  resetPersonalDashboard,
  updateDashboardLayout,
  updateDashboardSettings,
  updateService,
} from "@/api/dashboard";
import type {
  AppConfig,
  AuthSession,
  BookmarkImportResult,
  DashboardSettings,
  DashboardTarget,
  DashboardView,
  ServiceItem,
  ServiceItemRequest,
} from "@/api/types";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar";
import { Skeleton } from "@/components/ui/skeleton";
import { TooltipProvider } from "@/components/ui/tooltip";
import { AppSettingsSheet } from "@/components/AppSettingsSheet";
import { BookmarkImportDialog } from "@/components/BookmarkImportDialog";
import { DeleteServiceDialog } from "@/components/DeleteServiceDialog";
import { EmptyLibraryState } from "@/components/EmptyLibraryState";
import { InitialSetupScreen } from "@/components/InitialSetupScreen";
import { LoginDialog } from "@/components/LoginDialog";
import { ResetDashboardDialog } from "@/components/ResetDashboardDialog";
import { SearchBox } from "@/components/SearchBox";
import { ServiceCollection } from "@/components/ServiceCollection";
import { ServiceEditorSheet } from "@/components/ServiceEditorSheet";
import { ServiceViewToolbar } from "@/components/ServiceViewToolbar";
import { SidebarRail } from "@/components/SidebarRail";
import { useI18n } from "@/i18n";
import {
  buildGroupSummaries,
  buildServiceGroups,
  deriveCustomServiceOrder,
  mergeVisibleGroupOrder,
  mergeVisibleServiceOrder,
  normalizeGroupOrder,
  sortServices,
} from "@/lib/service-layout";
import type { ServiceSortMode } from "@/lib/service-layout";
import {
  loadRecentServiceUse,
  loadServiceViewPreferences,
  recordRecentServiceUse,
  saveServiceViewPreferences,
  type ServiceViewPreferences,
} from "@/lib/service-view-preferences";
import { canEditSiteTitle } from "@/lib/site-title-access";

const defaultSettings: DashboardSettings = { title: "Hopage" };

function App() {
  const { statusLabel, t } = useI18n();
  const [dashboard, setDashboard] = useState<DashboardView | null>(null);
  const [config, setConfig] = useState<AppConfig | null>(null);
  const [authSession, setAuthSession] = useState<AuthSession | null>(null);
  const [setupRequired, setSetupRequired] = useState<boolean | null>(null);
  const [activeTarget, setActiveTarget] = useState<DashboardTarget>("personal");
  const [selectedGroup, setSelectedGroup] = useState<string | null>(null);
  const [query, setQuery] = useState("");
  const [viewPreferences, setViewPreferences] = useState<ServiceViewPreferences>(() =>
    loadServiceViewPreferences(window.localStorage, "personal"));
  const [recentServiceUse, setRecentServiceUse] = useState<Record<string, number>>(() =>
    loadRecentServiceUse(window.localStorage, "personal"));
  const [isLoading, setIsLoading] = useState(true);
  const [isSwitchingTarget, setIsSwitchingTarget] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isEditMode, setIsEditMode] = useState(false);
  const [loginOpen, setLoginOpen] = useState(false);
  const [editorOpen, setEditorOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [resetOpen, setResetOpen] = useState(false);
  const [editingService, setEditingService] = useState<ServiceItem | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<ServiceItem | null>(null);
  const [isSaving, setIsSaving] = useState(false);
  const [isSavingSettings, setIsSavingSettings] = useState(false);
  const [isDeleting, setIsDeleting] = useState(false);
  const [isResetting, setIsResetting] = useState(false);
  const [isBackingUp, setIsBackingUp] = useState(false);
  const [isSavingLayout, setIsSavingLayout] = useState(false);
  const [importOpen, setImportOpen] = useState(false);
  const [isImporting, setIsImporting] = useState(false);
  const [importResult, setImportResult] = useState<BookmarkImportResult | null>(null);
  const [mutationError, setMutationError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const dashboardRequestId = useRef(0);
  const desiredTarget = useRef<DashboardTarget>("personal");

  const settings = dashboard?.settings ?? defaultSettings;
  const services = dashboard?.services ?? [];
  const canEdit = authSession?.authenticated === true &&
    (activeTarget === "personal" || authSession.isAdmin);

  const refreshDashboard = useCallback(async (target: DashboardTarget) => {
    const requestId = ++dashboardRequestId.current;
    const data = await getDashboard(target);
    if (requestId === dashboardRequestId.current && desiredTarget.current === target) {
      setDashboard(data);
    }
    return data;
  }, []);

  // Bootstrap must remain mount-only: changing language must not overwrite the
  // administrator's currently selected default dashboard with personal data.
  useEffect(() => {
    let isActive = true;
    const requestId = ++dashboardRequestId.current;
    async function bootstrap() {
      const setupStatus = await getSetupStatus();
      if (!isActive) return;
      setSetupRequired(setupStatus.setupRequired);
      if (setupStatus.setupRequired) {
        setError(null);
        return;
      }

      const [configData, sessionData, dashboardData] = await Promise.all([
        getAppConfig(),
        getAuthSession(),
        getDashboard("personal"),
      ]);
      if (!isActive) return;
      setConfig(configData);
      setAuthSession(sessionData);
      if (requestId === dashboardRequestId.current && desiredTarget.current === "personal") {
        setDashboard(dashboardData);
      }
      setError(null);
    }

    bootstrap()
      .catch((requestError: unknown) => {
        if (!isActive) return;
        setError(getRequestErrorMessage(requestError, t("error.dashboardUnavailable")));
      })
      .finally(() => {
        if (isActive) setIsLoading(false);
      });

    return () => {
      isActive = false;
    };
  }, []);

  useEffect(() => {
    document.title = settings.title;
  }, [settings.title]);

  useEffect(() => {
    setViewPreferences(loadServiceViewPreferences(window.localStorage, activeTarget));
    setRecentServiceUse(loadRecentServiceUse(window.localStorage, activeTarget));
  }, [activeTarget]);

  useEffect(() => {
    if (setupRequired !== false) return;

    const interval = window.setInterval(() => {
      if (document.visibilityState !== "visible") return;
      getAuthSession().then((sessionData) => {
        setAuthSession(sessionData);
        const currentTarget = desiredTarget.current;
        const target = sessionData.authenticated &&
          (currentTarget === "personal" || sessionData.isAdmin)
          ? currentTarget
          : "personal";
        if (!sessionData.authenticated || target !== currentTarget) {
          desiredTarget.current = target;
          setActiveTarget(target);
          setIsEditMode(false);
          setEditorOpen(false);
          setSettingsOpen(false);
          setResetOpen(false);
          setDeleteTarget(null);
          setImportOpen(false);
          setEditingService(null);
        }
        return refreshDashboard(target);
      }).catch(() => {
        // Keep the last visible dashboard during a transient refresh failure to avoid an empty-state flash.
      });
    }, 60_000);

    return () => window.clearInterval(interval);
  }, [refreshDashboard, setupRequired]);

  const groups = useMemo(
    () => buildGroupSummaries(services, dashboard?.groupOrder ?? []),
    [dashboard?.groupOrder, services],
  );

  useEffect(() => {
    if (selectedGroup && !groups.some((group) => group.name === selectedGroup)) {
      setSelectedGroup(null);
    }
  }, [groups, selectedGroup]);

  const visibleServices = useMemo(() => {
    const normalizedQuery = query.trim().toLowerCase();
    return services
      .filter((service) => {
        const matchesGroup = selectedGroup === null || service.group === selectedGroup;
        const searchable = [
          service.name,
          service.group,
          service.description,
          service.status,
          statusLabel(service.status),
          ...service.tags,
        ].join(" ").toLowerCase();
        return matchesGroup && (!normalizedQuery || searchable.includes(normalizedQuery));
      });
  }, [query, selectedGroup, services, statusLabel]);

  const visibleServiceGroups = useMemo(() => {
    if (viewPreferences.grouped) {
      return buildServiceGroups(
        visibleServices,
        dashboard?.groupOrder ?? [],
        viewPreferences.sortMode,
        recentServiceUse,
      );
    }
    return [{
      key: "",
      services: sortServices(visibleServices, viewPreferences.sortMode, recentServiceUse),
    }];
  }, [dashboard?.groupOrder, recentServiceUse, viewPreferences, visibleServices]);

  async function switchTarget(target: DashboardTarget) {
    if (target === activeTarget) return;
    const previousTarget = activeTarget;
    desiredTarget.current = target;
    // Close every mutation surface before the route target changes; otherwise stale form data
    // could be submitted to the newly selected personal or default dashboard.
    setIsEditMode(false);
    setEditorOpen(false);
    setSettingsOpen(false);
    setResetOpen(false);
    setDeleteTarget(null);
    setImportOpen(false);
    setEditingService(null);
    setActiveTarget(target);
    setIsSwitchingTarget(true);
    setIsLoading(true);
    setMutationError(null);
    setNotice(null);
    try {
      await refreshDashboard(target);
    } catch (requestError: unknown) {
      desiredTarget.current = previousTarget;
      setActiveTarget(previousTarget);
      setMutationError(getRequestErrorMessage(requestError, t("error.dashboardUnavailable")));
    } finally {
      setIsSwitchingTarget(false);
      setIsLoading(false);
    }
  }

  function toggleEditMode() {
    if (!canEdit || isSwitchingTarget) return;
    setIsEditMode((current) => !current);
    setMutationError(null);
    setNotice(null);
  }

  function saveViewPreferences(preferences: ServiceViewPreferences) {
    setViewPreferences(preferences);
    try {
      saveServiceViewPreferences(window.localStorage, activeTarget, preferences);
    } catch {
      // Browser privacy settings may reject local storage writes; the in-memory view still works.
    }
  }

  function handleGroupedChange(grouped: boolean) {
    saveViewPreferences({ ...viewPreferences, grouped });
  }

  function handleSortModeChange(sortMode: ServiceSortMode) {
    saveViewPreferences({ ...viewPreferences, sortMode });
  }

  function handleOpenService(service: ServiceItem) {
    try {
      setRecentServiceUse(recordRecentServiceUse(
        window.localStorage,
        activeTarget,
        service.id,
      ));
    } catch {
      setRecentServiceUse((current) => ({ ...current, [service.id]: Date.now() }));
    }
  }

  async function saveLayout(
    reorderedVisibleServiceIds: string[] | null,
    reorderedGroups: string[] | null,
  ) {
    if (!dashboard || !canEdit || isSavingLayout) return;

    const target = activeTarget;
    const customBaseline = deriveCustomServiceOrder(
      services,
      viewPreferences.grouped,
      viewPreferences.sortMode,
      recentServiceUse,
      dashboard.groupOrder,
    );
    const serviceIds = reorderedVisibleServiceIds
      ? mergeVisibleServiceOrder(customBaseline, reorderedVisibleServiceIds)
      : customBaseline;
    const groupOrder = reorderedGroups ?? normalizeGroupOrder(services, dashboard.groupOrder);
    const serviceById = new Map(services.map((service) => [service.id, service]));

    if (viewPreferences.sortMode !== "custom") {
      saveViewPreferences({ ...viewPreferences, sortMode: "custom" });
    }

    setIsSavingLayout(true);
    setMutationError(null);
    setDashboard((current) => current ? {
      ...current,
      source: target === "default" ? "default" : "personal",
      groupOrder,
      services: serviceIds.map((id) => serviceById.get(id)).filter((service): service is ServiceItem => Boolean(service)),
    } : current);

    try {
      await updateDashboardLayout(target, { serviceIds, groupOrder });
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.saveLayout"));
      await refreshAfterMutation(target);
    } finally {
      setIsSavingLayout(false);
    }
  }

  function handleReorderGroups(reorderedVisibleGroups: string[]) {
    if (!dashboard) return;
    const completeOrder = normalizeGroupOrder(services, dashboard.groupOrder);
    void saveLayout(null, mergeVisibleGroupOrder(completeOrder, reorderedVisibleGroups));
  }

  function openCreateEditor() {
    setEditingService(null);
    setMutationError(null);
    setNotice(null);
    setEditorOpen(true);
  }

  function openEditEditor(service: ServiceItem) {
    setEditingService(service);
    setMutationError(null);
    setNotice(null);
    setEditorOpen(true);
  }

  function openImportDialog() {
    setImportResult(null);
    setMutationError(null);
    setNotice(null);
    setImportOpen(true);
  }

  function openDeleteDialog(service: ServiceItem) {
    setMutationError(null);
    setNotice(null);
    setDeleteTarget(service);
  }

  function openResetDialog() {
    setMutationError(null);
    setNotice(null);
    setResetOpen(true);
  }

  async function refreshAfterMutation(target: DashboardTarget) {
    if (desiredTarget.current !== target) return;

    try {
      await refreshDashboard(target);
    } catch (requestError: unknown) {
      if (desiredTarget.current === target) {
        handleMutationFailure(requestError, t("error.dashboardUnavailable"));
      }
    }
  }

  async function handleSaveService(request: ServiceItemRequest) {
    const target = activeTarget;
    setIsSaving(true);
    setMutationError(null);
    try {
      if (editingService) {
        await updateService(target, editingService.id, request);
      } else {
        await createService(target, request);
      }
      setEditorOpen(false);
      setEditingService(null);
      await refreshAfterMutation(target);
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.saveService"));
    } finally {
      setIsSaving(false);
    }
  }

  async function handleDeleteService() {
    if (!deleteTarget) return;
    const target = activeTarget;
    setIsDeleting(true);
    setMutationError(null);
    try {
      await deleteService(target, deleteTarget.id);
      setDeleteTarget(null);
      await refreshAfterMutation(target);
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.deleteService"));
    } finally {
      setIsDeleting(false);
    }
  }

  async function handleSaveSettings(title: string) {
    const target = activeTarget;
    setIsSavingSettings(true);
    setMutationError(null);
    try {
      await updateDashboardSettings(target, { title });
      setSettingsOpen(false);
      await refreshAfterMutation(target);
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.saveSettings"));
    } finally {
      setIsSavingSettings(false);
    }
  }

  async function handleImportBookmarks(content: string, group: string) {
    if (!content.trim()) {
      setMutationError(t("error.chooseBookmarkFile"));
      return;
    }

    const target = activeTarget;
    setIsImporting(true);
    setMutationError(null);
    try {
      const result = await importBookmarks(target, { content, group });
      setImportResult(result);
      await refreshAfterMutation(target);
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.importBookmarks"));
    } finally {
      setIsImporting(false);
    }
  }

  async function handleResetDashboard() {
    setIsResetting(true);
    setMutationError(null);
    try {
      await resetPersonalDashboard();
      setResetOpen(false);
      setIsEditMode(false);
      setNotice(t("reset.success"));
      await refreshAfterMutation("personal");
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.resetDashboard"));
    } finally {
      setIsResetting(false);
    }
  }

  async function handleCreateBackup() {
    setIsBackingUp(true);
    setMutationError(null);
    try {
      const result = await createS3Backup();
      setNotice(t("backup.success", { objectName: result.objectName }));
    } catch (requestError: unknown) {
      handleMutationFailure(requestError, t("error.createBackup"));
    } finally {
      setIsBackingUp(false);
    }
  }

  function handleMutationFailure(requestError: unknown, fallback: string) {
    if (requestError instanceof ApiError && requestError.status === 401) {
      setIsEditMode(false);
      setAuthSession({ authenticated: false, isAdmin: false, name: null });
      setMutationError(t("auth.sessionExpired"));
      return;
    }
    setMutationError(getRequestErrorMessage(requestError, fallback));
  }

  const loginProviders = config?.authProviders ?? [];
  const authenticatedName = authSession?.name?.trim() || t("auth.signedInUser");
  const authenticatedRole = authSession?.isAdmin
    ? t("auth.administratorRole")
    : t("auth.userRole");

  if (setupRequired === true) {
    return <InitialSetupScreen />;
  }

  if (setupRequired === null) {
    return (
      <TooltipProvider>
        <main className="app-canvas flex min-h-svh items-center justify-center px-4 text-foreground">
          {error ? (
            <Alert variant="destructive" className="max-w-md">
              <AlertCircleIcon />
              <AlertTitle>{t("app.backendUnavailable")}</AlertTitle>
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          ) : (
            <Skeleton className="h-40 w-full max-w-md rounded-[14px]" />
          )}
        </main>
      </TooltipProvider>
    );
  }

  return (
    <TooltipProvider>
      <SidebarProvider className="app-shell">
        <div className="app-canvas flex min-h-svh w-full text-foreground">
          <SidebarRail
            title={settings.title}
            groups={groups}
            selectedGroup={selectedGroup}
            onSelect={setSelectedGroup}
            services={services}
            canEditTitle={canEditSiteTitle(authSession)}
            groupDragEnabled={isEditMode && canEdit && !isSavingLayout}
            onEditTitle={() => setSettingsOpen(true)}
            onReorderGroups={handleReorderGroups}
          />
          <SidebarInset className="glass-window max-w-full min-w-0 overflow-hidden">
            <div className="min-h-svh w-full max-w-full min-w-0 overflow-hidden px-3 py-3 sm:px-4 sm:py-4 md:min-h-[calc(100svh-1rem)] lg:px-5 lg:py-5">
              <header className="app-toolbar mb-4 flex min-w-0 items-center gap-2 overflow-hidden rounded-[14px] border p-3 sm:gap-3 sm:p-4">
                <SidebarTrigger className="shrink-0 md:hidden" />
                <div className="min-w-0 flex-1">
                  <SearchBox value={query} onChange={setQuery} />
                </div>
                <div className="flex shrink-0 items-center gap-1.5 sm:gap-2">
                  {authSession?.authenticated ? (
                    <>
                      <div
                        className="flex h-8 min-w-0 max-w-36 items-center gap-1.5 rounded-full border bg-background/65 px-2.5 text-xs shadow-xs sm:max-w-48 xl:max-w-64"
                        aria-label={t("auth.identityLabel", {
                          name: authenticatedName,
                          role: authenticatedRole,
                        })}
                        title={t("auth.identityLabel", {
                          name: authenticatedName,
                          role: authenticatedRole,
                        })}
                      >
                        {authSession.isAdmin ? (
                          <ShieldCheckIcon className="size-4 shrink-0 text-primary" aria-hidden="true" />
                        ) : (
                          <UserRoundIcon className="size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
                        )}
                        <span className="max-w-24 shrink-0 truncate font-medium">{authenticatedName}</span>
                        <span className="hidden shrink-0 text-muted-foreground xl:inline">
                          {authenticatedRole}
                        </span>
                      </div>
                      {authSession.isAdmin ? (
                        <Button
                          variant="outline"
                          size="sm"
                          disabled={isSwitchingTarget}
                          aria-label={activeTarget === "default" ? t("dashboard.myDashboard") : t("dashboard.manageDefault")}
                          onClick={() => switchTarget(activeTarget === "default" ? "personal" : "default")}
                        >
                          {activeTarget === "default"
                            ? <UserRoundIcon data-icon="inline-start" />
                            : <ShieldCheckIcon data-icon="inline-start" />}
                          <span className="hidden lg:inline">
                            {activeTarget === "default" ? t("dashboard.myDashboard") : t("dashboard.manageDefault")}
                          </span>
                        </Button>
                      ) : null}
                      <Button
                        variant={isEditMode ? "default" : "outline"}
                        size="sm"
                        disabled={isSwitchingTarget}
                        aria-label={isEditMode ? t("action.done") : t("action.edit")}
                        onClick={toggleEditMode}
                      >
                        {isEditMode
                          ? <CheckIcon data-icon="inline-start" />
                          : <PencilIcon data-icon="inline-start" />}
                        <span className="hidden sm:inline">
                          {isEditMode ? t("action.done") : t("action.edit")}
                        </span>
                      </Button>
                      <form action={getAuthLogoutUrl()} method="post">
                        <Button variant="outline" size="sm" type="submit" aria-label={t("auth.signOut")}>
                          <LogOutIcon data-icon="inline-start" />
                          <span className="hidden xl:inline">{t("auth.signOut")}</span>
                        </Button>
                      </form>
                    </>
                  ) : (
                    <Button size="sm" onClick={() => setLoginOpen(true)}>
                      <LogInIcon data-icon="inline-start" />
                      {t("auth.signIn")}
                    </Button>
                  )}
                </div>
              </header>

              {activeTarget === "default" ? (
                <Alert className="mb-4">
                  <ShieldCheckIcon />
                  <AlertTitle>{t("dashboard.defaultMode")}</AlertTitle>
                  <AlertDescription>{t("dashboard.defaultModeDescription")}</AlertDescription>
                </Alert>
              ) : null}

              {isEditMode ? (
                <section className="management-bar mb-4 flex min-w-0 flex-col gap-3 rounded-[14px] border p-3 sm:flex-row sm:items-center sm:justify-between sm:p-4">
                  <div className="min-w-0">
                    <h2 className="text-sm font-semibold">
                      {activeTarget === "default" ? t("dashboard.manageDefault") : t("dashboard.managePersonal")}
                    </h2>
                    <p className="mt-1 text-xs text-muted-foreground">
                      {activeTarget === "default"
                        ? t("dashboard.defaultModeDescription")
                        : t("dashboard.personalEditDescription")}
                    </p>
                  </div>
                  <div className="flex flex-wrap items-center gap-2">
                    <Button size="sm" onClick={openCreateEditor}>
                      <PlusIcon data-icon="inline-start" />
                      {t("action.add")}
                    </Button>
                    <Button variant="outline" size="sm" onClick={openImportDialog}>
                      <FileUpIcon data-icon="inline-start" />
                      {t("action.import")}
                    </Button>
                    <Button variant="outline" size="sm" asChild>
                      <a href={getBookmarkExportUrl(activeTarget)} download="hopage-bookmarks.html">
                        <DownloadIcon data-icon="inline-start" />
                        {t("action.export")}
                      </a>
                    </Button>
                    {activeTarget === "personal" && dashboard?.source === "personal" ? (
                      <Button variant="destructive" size="sm" onClick={openResetDialog}>
                        <RotateCcwIcon data-icon="inline-start" />
                        {t("action.reset")}
                      </Button>
                    ) : null}
                    {activeTarget === "default" && config?.backupAvailable ? (
                      <Button variant="outline" size="sm" disabled={isBackingUp} onClick={handleCreateBackup}>
                        <FileUpIcon data-icon="inline-start" />
                        {isBackingUp ? t("action.backingUp") : t("action.backup")}
                      </Button>
                    ) : null}
                  </div>
                </section>
              ) : null}

              {services.length === 0 && !isLoading && !error ? (
                <div className="mb-6">
                  <EmptyLibraryState
                    isEditMode={isEditMode}
                    canEdit={canEdit}
                    onAdd={openCreateEditor}
                    onImport={openImportDialog}
                    onEnableEdit={() => setIsEditMode(true)}
                  />
                </div>
              ) : null}

              {services.length > 0 && !isLoading ? (
                <ServiceViewToolbar
                  grouped={viewPreferences.grouped}
                  sortMode={viewPreferences.sortMode}
                  dragDisabledBySearch={isEditMode && query.trim().length > 0}
                  onGroupedChange={handleGroupedChange}
                  onSortModeChange={handleSortModeChange}
                />
              ) : null}

              {error ? (
                <Alert variant="destructive" className="mb-5">
                  <AlertCircleIcon />
                  <AlertTitle>{t("app.backendUnavailable")}</AlertTitle>
                  <AlertDescription>{error}</AlertDescription>
                </Alert>
              ) : null}

              {mutationError &&
              !editorOpen &&
              !settingsOpen &&
              !deleteTarget &&
              !resetOpen &&
              !importOpen ? (
                <Alert variant="destructive" className="mb-5">
                  <AlertCircleIcon />
                  <AlertTitle>{t("app.editFailed")}</AlertTitle>
                  <AlertDescription>{mutationError}</AlertDescription>
                </Alert>
              ) : null}

              {notice ? (
                <Alert className="mb-5">
                  <CheckIcon />
                  <AlertDescription>{notice}</AlertDescription>
                </Alert>
              ) : null}

              {isLoading ? (
                <LoadingGrid />
              ) : (
                <div className="flex flex-col gap-7 pb-3">
                  <ServiceCollection
                    title={selectedGroup ?? t("app.allServices")}
                    groups={visibleServiceGroups}
                    grouped={viewPreferences.grouped}
                    editMode={isEditMode && canEdit}
                    serviceDragEnabled={isEditMode && canEdit && !isSavingLayout && query.trim().length === 0}
                    onEdit={openEditEditor}
                    onDelete={openDeleteDialog}
                    onOpen={handleOpenService}
                    onReorderServices={(ids) => void saveLayout(ids, null)}
                  />
                  {visibleServices.length === 0 && services.length > 0 ? (
                    <Alert>
                      <AlertCircleIcon />
                      <AlertTitle>{t("app.noServicesFound")}</AlertTitle>
                      <AlertDescription>{t("app.tryAnotherFilter")}</AlertDescription>
                    </Alert>
                  ) : null}
                </div>
              )}
            </div>
          </SidebarInset>
        </div>

        <ServiceEditorSheet
          open={editorOpen}
          service={editingService}
          isSaving={isSaving}
          error={mutationError}
          groupSuggestions={groups.map((group) => group.name)}
          onOpenChange={(open) => {
            setEditorOpen(open);
            if (!open) {
              setEditingService(null);
              setMutationError(null);
            }
          }}
          onSave={handleSaveService}
        />
        <AppSettingsSheet
          open={settingsOpen}
          title={settings.title}
          isSaving={isSavingSettings}
          error={mutationError}
          onOpenChange={(open) => {
            setSettingsOpen(open);
            if (!open) setMutationError(null);
          }}
          onSave={handleSaveSettings}
        />
        <DeleteServiceDialog
          service={deleteTarget}
          isDeleting={isDeleting}
          error={mutationError}
          onOpenChange={(open) => {
            if (!open) {
              setDeleteTarget(null);
              setMutationError(null);
            }
          }}
          onConfirm={handleDeleteService}
        />
        <ResetDashboardDialog
          open={resetOpen}
          isResetting={isResetting}
          error={mutationError}
          onOpenChange={(open) => {
            setResetOpen(open);
            if (!open) setMutationError(null);
          }}
          onConfirm={handleResetDashboard}
        />
        <BookmarkImportDialog
          open={importOpen}
          isImporting={isImporting}
          result={importResult}
          error={mutationError}
          onOpenChange={(open) => {
            setImportOpen(open);
            if (!open) {
              setImportResult(null);
              setMutationError(null);
            }
          }}
          onImport={handleImportBookmarks}
        />
        <LoginDialog
          open={loginOpen}
          providers={loginProviders}
          onOpenChange={setLoginOpen}
        />
      </SidebarProvider>
    </TooltipProvider>
  );
}

function LoadingGrid() {
  const { t } = useI18n();
  return (
    <div className="service-launcher-grid grid gap-3" aria-label={t("app.loadingServices")}>
      {Array.from({ length: 12 }, (_, index) => (
        <Skeleton key={index} className="glass-card aspect-[2/3] rounded-[14px] border" />
      ))}
    </div>
  );
}

function getRequestErrorMessage(requestError: unknown, fallback: string) {
  return requestError instanceof Error && !(requestError instanceof TypeError)
    ? requestError.message
    : fallback;
}

export default App;
