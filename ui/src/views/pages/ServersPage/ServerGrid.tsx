import React, { useEffect, useRef, useState } from 'react';
import { NOTEBAR_STATUS, TOOLBAR_ITEM_TYPE } from '@veeam/components';
import { CheckmarkCircle, DismissCircle, DocumentCheckmark, PlayStart } from '@veeam/icons';
import {
    FilterToolbarSh,
    Grid,
    GridColumnJustify,
    GridSortDirections,
    NoteBarSh,
    SearchSh,
    ToolbarSh,
    useGlobalServices,
    useGridApi,
} from '@veeam-vspc/shared/components';
import { NotificationDialogsTextKeys } from '@veeam-vspc/shared/vspc/core';
import { StatusTypes } from '@veeam-vspc/shared/vspc/helpers';
import { observer } from 'mobx-react-lite';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';

import type { GridColumnProps, GridStore } from '@veeam-vspc/shared/components';

import type { BackupServer, FleetSummary, OperationResult } from '#/core/api';
import type { ServerFilter } from '#/core/helpers';

import { pageAddress } from '#/configs/enums';
import { usePluginApi } from '#/core/api';
import { dataSelectors } from '#/core/constants';
import { errorMessage, isOpen, runStateText, runStatus, scoreStatus, toServerPageRequest } from '#/core/helpers';
import { GridDateColumn, StatusCell } from '#/views/components';

type ServerRow = BackupServer & { rowKey: string };

/** While a check of the page is open, the grid does not wait for its own refresh, which comes every 60 seconds. */
const OpenRunRefresh = 5_000;

interface ServerToolbarProps {
    total: number;
    onOpen: (serverUid: string) => void;
    onStarted: (result: OperationResult) => void;
    onFailed: (message: string) => void;
}

const ServerToolbar: React.FC<ServerToolbarProps> = observer(({ total, onOpen, onStarted, onFailed }) => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const { notificationService } = useGlobalServices();
    const gridApi = useGridApi<ServerRow, unknown, ServerFilter>();
    const selected = gridApi?.selected ?? [];
    const [busy, setBusy] = useState(false);

    const start = (request: () => Promise<OperationResult>) => {
        setBusy(true);
        request()
            .then(result => {
                onStarted(result);
                gridApi?.reloadGrid();
            })
            .catch(reason => onFailed(errorMessage(reason, t($ => $.REQUEST_FAILED))))
            .finally(() => setBusy(false));
    };

    const single = selected.length === 1 ? selected[0] : undefined;

    return (
        <ToolbarSh
            isLastToolbar
            isAdaptiveLayoutEnabled
            items={[
                {
                    type: TOOLBAR_ITEM_TYPE.button,
                    iconSrc: <PlayStart />,
                    text: t($ => $.CHECK_SELECTED),
                    dataSelectorId: dataSelectors.servers.run,
                    disabled: busy || selected.length === 0,
                    onClick: () => start(() => api.runHealthChecks(selected.map(server => server.uid))),
                },
                {
                    type: TOOLBAR_ITEM_TYPE.button,
                    iconSrc: <DocumentCheckmark />,
                    text: t($ => $.OPEN_REPORT),
                    dataSelectorId: dataSelectors.servers.open,
                    disabled: !single?.latestReport,
                    onClick: () => single && onOpen(single.uid),
                },
                { type: TOOLBAR_ITEM_TYPE.separator },
                {
                    type: TOOLBAR_ITEM_TYPE.button,
                    iconSrc: <CheckmarkCircle />,
                    text: t($ => $.ANALYZE),
                    disabled: busy || !selected.some(server => !server.analyzed),
                    onClick: () => start(() => api.selectBackupServers(selected.map(server => server.uid), true)),
                },
                {
                    type: TOOLBAR_ITEM_TYPE.button,
                    iconSrc: <DismissCircle />,
                    text: t($ => $.EXCLUDE),
                    disabled: busy || !selected.some(server => server.analyzed),
                    onClick: () => start(() => api.selectBackupServers(selected.map(server => server.uid), false)),
                },
                { type: TOOLBAR_ITEM_TYPE.separator },
                {
                    type: TOOLBAR_ITEM_TYPE.button,
                    text: t($ => $.CHECK_ALL_SERVERS),
                    dataSelectorId: dataSelectors.servers.runAll,
                    disabled: busy || total === 0,
                    onClick: () =>
                        void notificationService.confirm(t($ => $.CHECK_ALL_SERVERS), t($ => $.CHECK_ALL_SERVERS_CONFIRMATION, { count: total })).then(key => {
                            if (key === NotificationDialogsTextKeys.Yes) {
                                start(() => api.runAllHealthChecks());
                            }
                        }),
                },
            ]}
        />
    );
});

/** The managed backup servers: whether each is analyzed, and its last health check. */
export const ServerGrid: React.FC = () => {
    const { t } = useTranslation();
    const navigate = useNavigate();
    const { pathname } = useLocation();
    const onOpen = (serverUid: string) => void navigate(`${pageAddress('Report', pathname)}?server=${encodeURIComponent(serverUid)}`);
    const api = usePluginApi();
    const gridApi = useRef<GridStore<ServerRow, unknown, ServerFilter>>(undefined);
    const timer = useRef<ReturnType<typeof setTimeout>>(undefined);
    const [summary, setSummary] = useState<FleetSummary>();
    const [note, setNote] = useState<{ status: NOTEBAR_STATUS; text: string }>();

    useEffect(() => () => clearTimeout(timer.current), []);

    const columns: GridColumnProps<ServerRow>[] = [
        {
            id: 'analyzed',
            title: t($ => $.ANALYZED),
            cell: server => (
                <StatusCell
                    status={server.analyzed ? StatusTypes.Success : StatusTypes.Disabled}
                    text={server.analyzed ? t($ => $.ANALYZED) : t($ => $.EXCLUDED)}
                />
            ),
            isSortable: false,
            width: 130,
        },
        {
            id: 'score',
            title: t($ => $.SCORE),
            cell: ({ latestReport }) =>
                latestReport ? (
                    <StatusCell
                        status={scoreStatus(latestReport)}
                        text={t($ => $.SCORE_VALUE, { score: latestReport.score })}
                    />
                ) : (
                    <StatusCell
                        status={StatusTypes.NotSet}
                        text={t($ => $.NOT_CHECKED)}
                    />
                ),
            width: 160,
        },
        { id: 'name', title: t($ => $.NAME), cell: server => server.name, minWidth: 200 },
        { id: 'companyName', title: t($ => $.COMPANY), cell: server => server.companyName || '-', minWidth: 180 },
        { id: 'version', title: t($ => $.VERSION), cell: server => server.version || '-', width: 170 },
        {
            id: 'criticals',
            title: t($ => $.CRITICAL),
            cell: ({ latestReport }) => latestReport?.criticals ?? '-',
            justify: GridColumnJustify.Right,
            headerJustify: GridColumnJustify.Right,
            isSortable: false,
            width: 100,
        },
        {
            id: 'warnings',
            title: t($ => $.WARNINGS),
            cell: ({ latestReport }) => latestReport?.warnings ?? '-',
            justify: GridColumnJustify.Right,
            headerJustify: GridColumnJustify.Right,
            isSortable: false,
            width: 110,
        },
        {
            id: 'state',
            title: t($ => $.HEALTH_CHECK),
            cell: ({ latestRun }) =>
                latestRun ? (
                    <StatusCell
                        status={runStatus(latestRun.state)}
                        text={runStateText(latestRun.state, t)}
                        message={latestRun.error}
                    />
                ) : (
                    '-'
                ),
            isSortable: false,
            width: 150,
        },
        { id: 'checkedAt', title: t($ => $.CHECKED_AT), cell: ({ latestRun }) => <GridDateColumn value={latestRun?.createdAt} />, width: 180 },
    ];

    return (
        <>
            {note && <NoteBarSh status={note.status}>{note.text}</NoteBarSh>}
            <Grid
                // Keys the saved columns and sort of every user. Never change it after a release.
                stateId='HealthCheck.Servers'
                data-selector-id={dataSelectors.servers.grid}
                api={gridApi}
                columns={columns}
                defaultColumnMinWidth={90}
                selection={{ field: 'rowKey', checkbox: true, multiple: true }}
                initialState={{ sort: { key: 'name', direction: GridSortDirections.Asc } }}
                accessibility={{ grid: { ariaLabel: t($ => $.BACKUP_SERVERS) } }}
                texts={{ empty: t($ => $.NO_SERVERS) }}
                onRowDoubleClick={index => {
                    const server = gridApi.current?.pageData[index];

                    if (server?.latestReport) {
                        onOpen(server.uid);
                    }
                }}
                data={params =>
                    api.getBackupServers(toServerPageRequest(params)).then(page => {
                        setSummary(page.summary);
                        clearTimeout(timer.current);

                        if (page.items.some(server => isOpen(server.latestRun))) {
                            timer.current = setTimeout(() => gridApi.current?.reloadGrid(), OpenRunRefresh);
                        }

                        return {
                            data: page.items.map(server => ({ ...server, rowKey: server.uid })),
                            meta: { pagingInfo: { total: page.paging.total } },
                        };
                    })
                }
                disableFiltersBar
                toolbar={
                    <>
                        <FilterToolbarSh
                            withFiltersBar
                            items={[
                                {
                                    type: TOOLBAR_ITEM_TYPE.customControl,
                                    render: () => (
                                        <SearchSh
                                            name='search'
                                            placeholder={t($ => $.SEARCH)}
                                            maxLength={125}
                                        />
                                    ),
                                },
                            ]}
                        />
                        <ServerToolbar
                            total={summary?.servers ?? 0}
                            onOpen={onOpen}
                            onStarted={result => result.message && setNote({ status: NOTEBAR_STATUS.info, text: result.message })}
                            onFailed={text => setNote({ status: NOTEBAR_STATUS.error, text })}
                        />
                    </>
                }
            />
        </>
    );
};
