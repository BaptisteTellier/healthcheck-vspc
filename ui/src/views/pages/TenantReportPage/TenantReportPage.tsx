import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Button, BUTTON_VIEW, Combobox, CONTROL_WIDTH, createSearchableControl, FieldLayout, NOTEBAR_STATUS, STACK_ALIGN, STACK_GAP, StackView } from '@veeam/components';
import { NoteBarSh, PortalSpinner } from '@veeam-vspc/shared/components';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';

import type { ReportTarget } from '#/core/api';

import { usePluginApi } from '#/core/api';
import { errorMessage, isOpen, runStateText, tenantsOf } from '#/core/helpers';
import { PanelView, TextWrap } from '#/views/components';

import { ReportView } from '../ReportView';

/** How often the page looks at a check that is in progress. */
const OpenRunRefresh = 4_000;

const searchable = createSearchableControl();

/** A tenant, one of its backup servers, and the full report. The choice is in the address, so a link and a reload keep it. */
export const TenantReportPage: React.FC = () => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const [parameters, setParameters] = useSearchParams();
    const [targets, setTargets] = useState<ReportTarget[]>();
    const [tenantUid, setTenantUid] = useState<string>();
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string>();

    const load = useCallback(
        () =>
            api
                .getReportTargets()
                .then(loaded => {
                    setTargets(loaded.items);
                    setError(undefined);
                })
                .catch(reason => setError(errorMessage(reason, t($ => $.REQUEST_FAILED)))),
        [api],
    );

    useEffect(() => void load(), [load]);

    const server = targets?.find(target => target.uid === parameters.get('server'));
    const checking = isOpen(server?.latestRun);

    useEffect(() => {
        if (!checking) {
            return;
        }

        const timer = setInterval(() => void load(), OpenRunRefresh);

        return () => clearInterval(timer);
    }, [checking, load]);

    const tenants = useMemo(() => tenantsOf(targets ?? [], t($ => $.PROVIDER_OWN)), [targets]);
    const tenant = tenantUid ?? server?.companyUid;
    const runId = parameters.get('run') ?? server?.latestReport?.id;

    const chooseTenant = (uid: string | undefined) => {
        const own = targets?.filter(target => target.companyUid === uid) ?? [];

        setTenantUid(uid);
        // Most tenants have one server: then there is nothing left to choose.
        setParameters(own.length === 1 ? { server: own[0].uid } : {});
    };

    const check = () => {
        if (!server) {
            return;
        }

        setBusy(true);
        api.runHealthChecks([server.uid])
            .then(() => {
                // The new report takes the place of an older one that is open.
                setParameters({ server: server.uid });

                return load();
            })
            .catch(reason => setError(errorMessage(reason, t($ => $.REQUEST_FAILED))))
            .finally(() => setBusy(false));
    };

    if (!targets && !error) {
        return <PortalSpinner />;
    }

    return (
        <>
            <PanelView>
                <StackView
                    gap={STACK_GAP.l}
                    align={STACK_ALIGN.end}
                    style={{ flexWrap: 'wrap' }}
                >
                    <FieldLayout label={t($ => $.TENANT)}>
                        <Combobox
                            data={tenants}
                            valueGetter={item => item.uid}
                            textGetter={item => item.name}
                            value={tenant}
                            onChange={chooseTenant}
                            controlRenderer={searchable}
                            width={CONTROL_WIDTH.m}
                            accessibility={{ control: { ariaLabel: t($ => $.TENANT) } }}
                        />
                    </FieldLayout>
                    <FieldLayout label={t($ => $.BACKUP_SERVER)}>
                        <Combobox
                            data={targets?.filter(target => target.companyUid === tenant) ?? []}
                            valueGetter={item => item.uid}
                            textGetter={item => item.name}
                            value={server?.uid}
                            onChange={uid => setParameters(uid ? { server: uid } : {})}
                            disabled={!tenant}
                            width={CONTROL_WIDTH.m}
                            accessibility={{ control: { ariaLabel: t($ => $.BACKUP_SERVER) } }}
                        />
                    </FieldLayout>
                    <Button
                        view={server && !server.latestReport ? BUTTON_VIEW.primary : BUTTON_VIEW.secondary}
                        disabled={!server || busy || checking}
                        onClick={check}
                    >
                        {t($ => $.CHECK_SELECTED)}
                    </Button>
                </StackView>

                {error && <NoteBarSh status={NOTEBAR_STATUS.error}>{error}</NoteBarSh>}
                {!server && !error && <TextWrap>{targets?.length ? t($ => $.CHOOSE_SERVER_HINT) : t($ => $.NO_SERVERS)}</TextWrap>}
                {server?.latestRun && checking && (
                    <NoteBarSh status={NOTEBAR_STATUS.info}>{`${t($ => $.HEALTH_CHECK)}: ${runStateText(server.latestRun.state, t)}`}</NoteBarSh>
                )}
                {server?.latestRun?.state === 'Failed' && (
                    <NoteBarSh status={NOTEBAR_STATUS.error}>
                        <TextWrap>{server.latestRun.error ?? t($ => $.RUN_FAILED)}</TextWrap>
                    </NoteBarSh>
                )}
                {server && !server.latestRun && <TextWrap>{t($ => $.NOT_CHECKED)}</TextWrap>}
            </PanelView>

            {server && runId && (
                <ReportView
                    key={runId}
                    runId={runId}
                    onOpen={id => setParameters({ server: server.uid, run: id })}
                />
            )}
        </>
    );
};
