/**
 * Copyright © Veeam Software Group GmbH.
 */

// NOTICE: This file contains code generated or modified with AI assistance.

import { appMountPath } from '@veeam-vspc/shared/vspc/helpers';

import type { TransportRequestOptions, TransportService } from '@veeam-vspc/shared/generic/core';
import type { BaseRequestData } from '@veeam-vspc/shared/generic/interfaces';

import type {
    BackupServerPage,
    BackupServerPageRequest,
    FleetDashboard,
    HealthReport,
    HealthRunPage,
    HealthRunPageRequest,
    NotificationCapabilities,
    OperationResult,
    PluginSettings,
    PortalMenu,
    ReportFile,
    ReportTarget,
} from './models';

/**
 * The plugin's own API through the portal's transport, which owns the token and its refresh; a plugin
 * call supplies its own `appMountPath` prefix and turns the configured portal ones off.
 *
 * A failed call rejects with the response body, `{ errors: [{ message, type, code }] }`, and the transport
 * also shows the portal's error dialog for it unless the call says `notShowDefaultError`. The calls here
 * keep the dialog away, because the page that makes them shows the reason itself (`errorMessage` reads it),
 * and an operator should not see one failure twice. A caller with no place of its own to show a failure,
 * such as the grid's data loader, passes `showDefaultError` and leaves the telling to the portal.
 */
const pluginRequest = (showDefaultError: boolean): Partial<TransportRequestOptions> => ({
    skipBaseUrl: true,
    skipRestPrefix: true,
    notShowDefaultError: !showDefaultError,
});

const at = (url: string) => `${appMountPath}${url}`;

export class PluginApi {
    constructor(private readonly transport: TransportService<unknown>) {}

    get<TResponse>(url: string, showDefaultError = false): Promise<TResponse> {
        return this.transport.get<unknown, TResponse>(at(url), undefined, pluginRequest(showDefaultError));
    }

    // The transport intersects every body with its own two optional flags, so the cast happens once
    // here rather than at every call site.
    post<TBody, TResponse>(url: string, body?: TBody, showDefaultError = false): Promise<TResponse> {
        return this.transport.post<TBody, TResponse>(at(url), body as (TBody & BaseRequestData) | undefined, pluginRequest(showDefaultError));
    }

    put<TBody, TResponse>(url: string, body: TBody, showDefaultError = false): Promise<TResponse> {
        return this.transport.put<TBody, TResponse>(at(url), body as TBody & BaseRequestData, pluginRequest(showDefaultError));
    }

    /** One page of the managed backup servers. The service filters, sorts and pages. */
    getBackupServers(request: BackupServerPageRequest): Promise<BackupServerPage> {
        return this.post('/api/v1/healthchecks/servers/page', request, true);
    }

    selectBackupServers(backupServerUids: string[], analyzed: boolean): Promise<OperationResult> {
        return this.put('/api/v1/healthchecks/servers/selection', { backupServerUids, analyzed });
    }

    getDashboard(): Promise<FleetDashboard> {
        return this.get('/api/v1/healthchecks/dashboard');
    }

    getReportTargets(): Promise<{ items: ReportTarget[] }> {
        return this.get('/api/v1/healthchecks/targets');
    }

    getPortalMenu(): Promise<PortalMenu> {
        return this.get('/api/v1/settings/menu');
    }

    savePortalMenu(menu: PortalMenu): Promise<PortalMenu> {
        return this.put('/api/v1/settings/menu', menu);
    }

    /** Queues the checks and returns at once. The state of each run is in the pages. */
    runHealthChecks(backupServerUids: string[]): Promise<OperationResult> {
        return this.post('/api/v1/healthchecks/run', { backupServerUids });
    }

    runAllHealthChecks(): Promise<OperationResult> {
        return this.post('/api/v1/healthchecks/run', { allServers: true });
    }

    getHealthRuns(request: HealthRunPageRequest): Promise<HealthRunPage> {
        return this.post('/api/v1/healthchecks/runs/page', request, true);
    }

    getHealthReport(runId: string): Promise<HealthReport> {
        return this.get(`/api/v1/healthchecks/reports/${encodeURIComponent(runId)}`);
    }

    exportHealthReport(runId: string, anonymized: boolean): Promise<ReportFile> {
        return this.get(`/api/v1/healthchecks/reports/${encodeURIComponent(runId)}/html?anonymized=${anonymized}`);
    }

    emailHealthReport(runId: string): Promise<OperationResult> {
        return this.post(`/api/v1/healthchecks/reports/${encodeURIComponent(runId)}/email`);
    }

    getSettings(): Promise<PluginSettings> {
        return this.get('/api/v1/settings');
    }

    saveSettings(settings: PluginSettings): Promise<PluginSettings> {
        return this.put('/api/v1/settings', settings);
    }

    getEmailCapabilities(): Promise<NotificationCapabilities> {
        return this.get('/api/v1/settings/email/capabilities');
    }

    sendTestEmail(): Promise<OperationResult> {
        return this.post('/api/v1/settings/email/test');
    }

    getAbout(): Promise<{ version: string }> {
        return this.get('/api/v1/about');
    }
}
