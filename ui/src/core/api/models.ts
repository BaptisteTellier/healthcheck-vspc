// The browser's view of the service's WebUi/spec/swagger.json, written by hand.

export type HealthRunState = 'Queued' | 'Running' | 'Completed' | 'Failed';
export type HealthRunTrigger = 'Manual' | 'Scheduled';
export type FindingSeverity = 'Info' | 'Warning' | 'Critical';
export type FindingCategory = 'BackupServer' | 'License' | 'Infrastructure' | 'Repositories' | 'Jobs' | 'Security';
export type CheckOutcome = 'Passed' | 'Failed' | 'NotEvaluated';
export type KpiTone = 'Neutral' | 'Good' | 'Warning' | 'Critical';
export type ScheduleMode = 'Disabled' | 'Daily' | 'Weekly';
export type EmailMode = 'Never' | 'OnProblems' | 'Always';
export type WeekDay = 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday' | 'Sunday';

export interface PagingInfo {
    total: number;
    offset: number;
    limit: number;
}

export interface OperationResult {
    succeeded: boolean;
    message?: string;
}

export interface HealthRun {
    id: string;
    backupServerUid: string;
    serverName: string;
    companyName: string;
    state: HealthRunState;
    trigger: HealthRunTrigger;
    createdAt: string;
    finishedAt?: string;
    score?: number;
    criticals: number;
    warnings: number;
    infos: number;
    error?: string;
    // The figures of the dashboard. Absent: not collected.
    jobs?: number;
    failedJobs?: number;
    sessionSuccessPercent?: number;
    capacityGb?: number;
    freeGb?: number;
    licenseUsedPercent?: number;
    licenseDaysLeft?: number;
    compliancePercent?: number;
}

export interface BackupServer {
    uid: string;
    name: string;
    companyName: string;
    version: string;
    companyUid: string;
    analyzed: boolean;
    /** The last health check, whatever became of it. */
    latestRun?: HealthRun;
    /** The last health check that gave a report. */
    latestReport?: HealthRun;
}

export interface FleetSummary {
    servers: number;
    withReport: number;
    withCriticals: number;
    withWarnings: number;
    healthy: number;
    failed: number;
    running: number;
    excluded: number;
    averageScore?: number;
}

export interface BackupServerPageRequest {
    offset?: number;
    limit?: number;
    search?: string;
    onlyAnalyzed?: boolean;
    sortBy?: string;
    sortDescending?: boolean;
}

export interface BackupServerPage {
    items: BackupServer[];
    paging: PagingInfo;
    /** Of every analyzed server, whatever the page and the search. */
    summary: FleetSummary;
}

export interface FleetDashboard {
    summary: FleetSummary;
    /** The checks that at least one server does not meet, the worst first, with the number of servers. */
    checks: { id: string; title: string; criticals: number; warnings: number; infos: number }[];
    jobs: number;
    failedJobs: number;
    capacityGb: number;
    freeGb: number;
    licensesExpiring: number;
}

export interface ReportTarget {
    uid: string;
    name: string;
    companyUid: string;
    companyName: string;
    latestRun?: HealthRun;
    latestReport?: HealthRun;
}

/** The pages with an entry in the Home menu of the portal. */
export interface PortalMenu {
    servers: boolean;
    dashboard: boolean;
    reports: boolean;
}

export interface HealthRunPageRequest {
    backupServerUid?: string;
    offset?: number;
    limit?: number;
}

export interface HealthRunPage {
    items: HealthRun[];
    paging: PagingInfo;
}

export interface HealthFinding {
    id: string;
    category: FindingCategory;
    severity: FindingSeverity;
    title: string;
    detail: string;
    recommendation: string;
    objects: { name: string; note?: string }[];
}

export interface HealthCheckResult {
    id: string;
    category: FindingCategory;
    title: string;
    outcome: CheckOutcome;
}

export interface HealthReportSection {
    id: string;
    title: string;
    note?: string;
    columns: { title: string; numeric: boolean }[];
    rows: string[][];
}

export interface HealthReport {
    run: HealthRun;
    serverVersion: string;
    apiVersion: string;
    windowDays: number;
    kpis: { label: string; value: string; note: string; tone: KpiTone }[];
    findings: HealthFinding[];
    checks: HealthCheckResult[];
    sections: HealthReportSection[];
    /** By day (Monday first) and hour. Empty when the sessions were not collected. */
    concurrency: number[][];
    gaps: { resource: string; reason: string }[];
}

export interface ReportFile {
    fileName: string;
    content: string;
}

export interface NotificationCapabilities {
    canSend: boolean;
    smtpConfigured: boolean;
    senderConfigured: boolean;
    notificationsEnabled: boolean;
    senderAddress?: string;
}

export interface PluginSettings {
    schedule: ScheduleMode;
    scheduleDay: WeekDay;
    scheduleHour: number;
    windowDays: number;
    keepReports: number;
    repositoryWarningPercent: number;
    repositoryCriticalPercent: number;
    raiseAlarms: boolean;
    email: EmailMode;
    notificationAddress?: string;
    /** Read only: the time zone of the schedule. */
    serverTimeZone?: string;
}
