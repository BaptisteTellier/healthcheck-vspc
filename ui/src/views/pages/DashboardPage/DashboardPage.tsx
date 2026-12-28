import React, { useCallback } from 'react';
import {
    CHART_COLOR,
    CHART_SIZE,
    ChartTableLegend,
    designTokens,
    DonutChart,
    INDENT,
    LinkButton,
    NOTEBAR_STATUS,
    STACK_ALIGN,
    STACK_DIRECTION,
    STACK_DISTRIBUTION,
    STACK_GAP,
    StackView,
    Text,
    TEXT_SIZE,
    TEXT_WEIGHT,
    Widget,
} from '@veeam/components';
import { Grid, GridColumnJustify, GridSortDirections, NoteBarSh } from '@veeam-vspc/shared/components';
import { getStatusIcon, StatusTypes } from '@veeam-vspc/shared/vspc/helpers';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import styled from 'styled-components';

import type { GridColumnProps } from '@veeam-vspc/shared/components';

import type { BackupServer } from '#/core/api';
import type { FigureKey } from '#/core/helpers';

import { pageAddress } from '#/configs/enums';
import { usePluginApi } from '#/core/api';
import { dataSelectors } from '#/core/constants';
import { buildFigures, capacityText, percentText, scoreStatus, toServerPageRequest } from '#/core/helpers';
import { usePolledResource } from '#/core/hooks';
import { GridDateColumn, StatusCell, TextWrap } from '#/views/components';

const RefreshInterval = 30_000;
/** The worst first. The list in each report is complete. */
const ShownChecks = 8;

const Page = styled.div`
    display: flex;
    flex-direction: column;
    gap: ${designTokens.spacingS8.getVar()};
`;

const Tiles = styled.div<{ $width: number }>`
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(${({ $width }) => $width}px, 1fr));
    gap: ${designTokens.spacingS8.getVar()};
`;

const Tile = styled.div`
    padding: ${designTokens.spacingM16.getVar()};
    background-color: ${designTokens.colorBackgroundDefaultTertiary.getVar()};
    border-radius: ${designTokens.widgetBorderRadius.getVar()};
`;

/** All analyzed backup servers at a glance: the figures, their health, the checks they fail most, and a line for each. */
export const DashboardPage: React.FC = () => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const navigate = useNavigate();
    const { pathname } = useLocation();
    const load = useCallback(() => api.getDashboard(), [api]);
    const { data, loading, failed } = usePolledResource(load, RefreshInterval);

    const openReport = (server: BackupServer) => void navigate(`${pageAddress('Report', pathname)}?server=${encodeURIComponent(server.uid)}`);

    const labels: Record<FigureKey, string> = {
        score: t($ => $.AVERAGE_SCORE),
        critical: t($ => $.WITH_CRITICAL_FINDINGS),
        failedServers: t($ => $.COULD_NOT_BE_CHECKED),
        failedJobs: t($ => $.FAILED_JOBS),
        capacity: t($ => $.CAPACITY_USED),
        licenses: t($ => $.LICENSES_EXPIRING),
    };

    const slices = data
        ? [
              { label: t($ => $.WITH_CRITICAL_FINDINGS), count: data.summary.withCriticals, color: CHART_COLOR.statusError },
              { label: t($ => $.WITH_WARNINGS), count: data.summary.withWarnings, color: CHART_COLOR.statusWarning },
              { label: t($ => $.HEALTHY), count: data.summary.healthy, color: CHART_COLOR.statusSuccess },
              { label: t($ => $.NOT_CHECKED), count: data.summary.servers - data.summary.withReport, color: CHART_COLOR.statusInfo },
          ]
        : [];

    const number = { justify: GridColumnJustify.Right, headerJustify: GridColumnJustify.Right };
    const columns: GridColumnProps<BackupServer>[] = [
        {
            id: 'score',
            title: t($ => $.SCORE),
            cell: ({ latestReport }) => (
                <StatusCell
                    status={latestReport ? scoreStatus(latestReport) : StatusTypes.NotSet}
                    text={latestReport ? t($ => $.SCORE_VALUE, { score: latestReport.score }) : t($ => $.NOT_CHECKED)}
                />
            ),
            width: 150,
        },
        {
            id: 'name',
            title: t($ => $.BACKUP_SERVER),
            cell: server => (server.latestReport ? <LinkButton onClick={() => openReport(server)}>{server.name}</LinkButton> : server.name),
            minWidth: 180,
        },
        { id: 'companyName', title: t($ => $.TENANT), cell: server => server.companyName || '-', minWidth: 160 },
        { id: 'criticals', title: t($ => $.CRITICAL), cell: server => server.latestReport?.criticals ?? '-', isSortable: false, width: 90, ...number },
        { id: 'warnings', title: t($ => $.WARNINGS), cell: server => server.latestReport?.warnings ?? '-', isSortable: false, width: 100, ...number },
        { id: 'sessionSuccessPercent', title: t($ => $.SUCCESS_RATE), cell: server => percentText(server.latestReport?.sessionSuccessPercent), width: 130, ...number },
        {
            id: 'capacity',
            title: t($ => $.CAPACITY_USED),
            cell: ({ latestReport }) => capacityText(latestReport?.capacityGb, latestReport?.freeGb),
            isSortable: false,
            width: 200,
            ...number,
        },
        { id: 'license', title: t($ => $.LICENSE_USED), cell: server => percentText(server.latestReport?.licenseUsedPercent), isSortable: false, width: 120, ...number },
        { id: 'compliancePercent', title: t($ => $.COMPLIANCE), cell: server => percentText(server.latestReport?.compliancePercent), width: 120, ...number },
        { id: 'checkedAt', title: t($ => $.CHECKED_AT), cell: server => <GridDateColumn value={server.latestRun?.createdAt} />, width: 170 },
    ];

    return (
        <Page data-selector-id={dataSelectors.dashboard.root}>
            {/* The last answer stays on screen when a refresh fails, and this says that it may be old. */}
            {failed && <NoteBarSh status={NOTEBAR_STATUS.error}>{t($ => $.FAILED_TO_LOAD_DATA)}</NoteBarSh>}

            {data && (
                <Tiles $width={190}>
                    {buildFigures(data).map(figure => (
                        <Tile key={figure.key}>
                            <TextWrap>{labels[figure.key]}</TextWrap>
                            <StackView
                                gap={STACK_GAP.s}
                                align={STACK_ALIGN.center}
                            >
                                {figure.status && getStatusIcon(figure.status)}
                                <Text
                                    size={TEXT_SIZE.xl}
                                    weight={TEXT_WEIGHT.semiBold}
                                >
                                    {figure.value}
                                </Text>
                            </StackView>
                        </Tile>
                    ))}
                </Tiles>
            )}

            <Tiles $width={340}>
                <Widget
                    title={t($ => $.FLEET_HEALTH)}
                    subTitle={data && data.summary.excluded > 0 ? t($ => $.EXCLUDED_COUNT, { count: data.summary.excluded }) : undefined}
                    loading={loading}
                    noData={!!data && data.summary.withReport === 0}
                    emptyWidgetTitle={t($ => $.DASHBOARD_EMPTY)}
                    emptyWidgetText={t($ => $.DASHBOARD_EMPTY_HINT)}
                >
                    <StackView
                        gap={STACK_GAP.l}
                        align={STACK_ALIGN.center}
                        distribution={STACK_DISTRIBUTION.center}
                        spaceAll={INDENT.m}
                    >
                        <DonutChart
                            size={CHART_SIZE.l}
                            hasTooltip
                            totalLabel={`${t($ => $.SERVERS)}:`}
                            data={slices}
                            accessibility={{ description: t($ => $.FLEET_HEALTH) }}
                        />
                        <ChartTableLegend
                            data={slices}
                            texts={{ name: t($ => $.STATUS), value: t($ => $.SERVERS) }}
                        />
                    </StackView>
                </Widget>

                <Widget
                    title={t($ => $.MOST_COMMON_FINDINGS)}
                    loading={loading}
                    noData={!!data && data.checks.length === 0}
                    emptyWidgetTitle={data?.summary.withReport ? t($ => $.NOTHING_TO_REPORT) : t($ => $.DASHBOARD_EMPTY)}
                    emptyWidgetText={data?.summary.withReport ? undefined : t($ => $.DASHBOARD_EMPTY_HINT)}
                >
                    <StackView
                        direction={STACK_DIRECTION.column}
                        gap={STACK_GAP.s}
                        align={STACK_ALIGN.fill}
                        spaceAll={INDENT.s}
                    >
                        {(data?.checks ?? []).slice(0, ShownChecks).map(check => (
                            <StackView
                                key={check.id}
                                distribution={STACK_DISTRIBUTION.between}
                                gap={STACK_GAP.m}
                                data-selector-id={dataSelectors.dashboard.check}
                            >
                                <StackView
                                    gap={STACK_GAP.s}
                                    align={STACK_ALIGN.center}
                                >
                                    {getStatusIcon(check.criticals > 0 ? StatusTypes.Error : check.warnings > 0 ? StatusTypes.Warning : StatusTypes.Info)}
                                    <TextWrap>{check.title}</TextWrap>
                                </StackView>
                                <Text weight={TEXT_WEIGHT.semiBold}>{t($ => $.SERVERS_COUNT, { count: check.criticals + check.warnings + check.infos })}</Text>
                            </StackView>
                        ))}
                    </StackView>
                </Widget>
            </Tiles>

            <div style={{ height: 480 }}>
                <Grid
                    stateId='HealthCheck.Dashboard'
                    columns={columns}
                    defaultColumnMinWidth={90}
                    initialState={{ sort: { key: 'score', direction: GridSortDirections.Asc } }}
                    accessibility={{ grid: { ariaLabel: t($ => $.BACKUP_SERVERS) } }}
                    texts={{ empty: t($ => $.NO_SERVERS) }}
                    data={params =>
                        api.getBackupServers({ ...toServerPageRequest(params), onlyAnalyzed: true }).then(page => ({
                            data: page.items,
                            meta: { pagingInfo: { total: page.paging.total } },
                        }))
                    }
                    disableFiltersBar
                />
            </div>
        </Page>
    );
};
