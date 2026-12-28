import { RequestGridSortDirections } from '@veeam-vspc/shared/components';
import { dataSizeToString, StatusTypes } from '@veeam-vspc/shared/vspc/helpers';

import type { RequestParamsSh } from '@veeam-vspc/shared/components';

import type { BackupServerPageRequest, FleetDashboard, ReportTarget } from '#/core/api';

export interface ServerFilter {
    search?: string;
}

export const toServerPageRequest = ({ start, limit, sort, filter }: RequestParamsSh<ServerFilter>): BackupServerPageRequest => ({
    offset: start,
    limit,
    sortBy: sort?.[0]?.property,
    sortDescending: sort?.[0]?.direction === RequestGridSortDirections.Desc,
    ...(filter?.search?.trim() && { search: filter.search.trim() }),
});

export interface Tenant {
    uid: string;
    name: string;
}

/** The companies that have a backup server, each once. The provider's own servers belong to no company. */
export const tenantsOf = (targets: readonly ReportTarget[], unnamed: string): Tenant[] =>
    [...new Map(targets.map(target => [target.companyUid, { uid: target.companyUid, name: target.companyName || unnamed }])).values()].sort((a, b) =>
        a.name.localeCompare(b.name),
    );

export const usedPercent = (capacityGb?: number, freeGb?: number): number | undefined =>
    capacityGb && freeGb !== undefined ? Math.round(((capacityGb - freeGb) / capacityGb) * 100) : undefined;

const Gigabyte = 1_073_741_824;

/** The one decimal is needed: without it the kit changes the unit only for exact multiples of 1024, and shows the rest in bytes. */
export const capacityText = (capacityGb?: number, freeGb?: number): string => {
    const used = usedPercent(capacityGb, freeGb);

    return used === undefined || !capacityGb ? '-' : `${used}% / ${dataSizeToString(Math.round(capacityGb * Gigabyte), 1)}`;
};

export const percentText = (value?: number): string => (value === undefined ? '-' : `${value}%`);

export type FigureKey = 'score' | 'critical' | 'failedServers' | 'failedJobs' | 'capacity' | 'licenses';

export interface Figure {
    key: FigureKey;
    value: string;
    status?: StatusTypes;
}

/** The numbers at the top of the dashboard. A zero is good news only when a report says so: without one there is no news. */
export const buildFigures = ({ summary, failedJobs, jobs, capacityGb, freeGb, licensesExpiring }: FleetDashboard): Figure[] => {
    const known = summary.withReport > 0;
    const status = (value: number, bad: StatusTypes) => (!known ? undefined : value > 0 ? bad : StatusTypes.Success);

    return [
        { key: 'score', value: summary.averageScore === undefined ? '-' : `${summary.averageScore} / 100` },
        { key: 'critical', value: known ? `${summary.withCriticals}` : '-', status: status(summary.withCriticals, StatusTypes.Error) },
        { key: 'failedServers', value: `${summary.failed}`, status: summary.failed > 0 ? StatusTypes.Error : undefined },
        { key: 'failedJobs', value: known ? `${failedJobs} / ${jobs}` : '-', status: status(failedJobs, StatusTypes.Warning) },
        { key: 'capacity', value: percentText(usedPercent(capacityGb, freeGb)) },
        { key: 'licenses', value: known ? `${licensesExpiring}` : '-', status: status(licensesExpiring, StatusTypes.Warning) },
    ];
};
