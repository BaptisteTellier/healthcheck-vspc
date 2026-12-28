import {
    DocumentCheckmark,
    DocumentCheckmarkFilled,
    FlagCheckered,
    FlagCheckeredFilled,
    Home,
    HomeFilled,
    Settings,
    SettingsFilled,
} from '@veeam/icons';
import { RouteLevels } from '@veeam-vspc/shared/vspc/stores';

import type { VspcAppRouteItem } from '@veeam-vspc/shared/components';

import type { PluginLang } from '#/configs/languages';

import { PortalPaths, RouteIds, RoutePaths } from '#/configs/enums';
import { PortalPage } from '#/views/components';
import { DashboardPage } from '#/views/pages/DashboardPage';
import { GettingStartedPage } from '#/views/pages/GettingStartedPage';
import { ServersPage } from '#/views/pages/ServersPage';
import { TenantReportPage } from '#/views/pages/TenantReportPage';

export const allRoutes: Record<RouteIds, VspcAppRouteItem> = {
    [RouteIds.GettingStarted]: {
        path: RoutePaths.GettingStarted,
        exact: true,
        index: true,
        component: GettingStartedPage,
        navIcon: ({ active }) => (active ? <FlagCheckeredFilled /> : <FlagCheckered />),
        level: RouteLevels.NavMenuItem,
        navNameKey: 'GETTING_STARTED' as PluginLang['GETTING_STARTED'],
    },
    [RouteIds.Servers]: {
        path: RoutePaths.Servers,
        exact: true,
        component: ServersPage,
        navIcon: ({ active }) => (active ? <SettingsFilled /> : <Settings />),
        level: RouteLevels.NavMenuItem,
        navNameKey: 'SERVERS_AND_SCHEDULE' as PluginLang['SERVERS_AND_SCHEDULE'],
    },
    [RouteIds.Dashboard]: {
        path: RoutePaths.Dashboard,
        exact: true,
        component: DashboardPage,
        navIcon: ({ active }) => (active ? <HomeFilled /> : <Home />),
        level: RouteLevels.NavMenuItem,
        navNameKey: 'DASHBOARD' as PluginLang['DASHBOARD'],
    },
    [RouteIds.Report]: {
        path: RoutePaths.Report,
        exact: true,
        component: TenantReportPage,
        navIcon: ({ active }) => (active ? <DocumentCheckmarkFilled /> : <DocumentCheckmark />),
        level: RouteLevels.NavMenuItem,
        navNameKey: 'TENANT_REPORT' as PluginLang['TENANT_REPORT'],
    },
};

/** The pages in the window of the plugin, in the order of its menu. */
export const pluginRoutes: VspcAppRouteItem[] = [
    allRoutes[RouteIds.GettingStarted],
    allRoutes[RouteIds.Servers],
    allRoutes[RouteIds.Dashboard],
    allRoutes[RouteIds.Report],
];

const ServersPortalPage = () => (
    <PortalPage titleKey='SERVERS_AND_SCHEDULE'>
        <ServersPage />
    </PortalPage>
);

const DashboardPortalPage = () => (
    <PortalPage titleKey='DASHBOARD'>
        <DashboardPage />
    </PortalPage>
);

const ReportPortalPage = () => (
    <PortalPage titleKey='TENANT_REPORT'>
        <TenantReportPage />
    </PortalPage>
);

/** The pages that the portal shows in a frame. They stand beside the layout, because the portal draws the menu around them. */
export const portalRoutes: VspcAppRouteItem[] = [
    { path: PortalPaths.Servers, exact: true, component: ServersPortalPage },
    { path: PortalPaths.Dashboard, exact: true, component: DashboardPortalPage },
    { path: PortalPaths.Report, exact: true, component: ReportPortalPage },
];
