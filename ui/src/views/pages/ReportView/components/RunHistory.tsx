import React, { useEffect, useState } from 'react';
import { LinkButton } from '@veeam/components';
import { useGlobalAppData } from '@veeam-vspc/shared/components';
import { renderShortDateAndTimeForColumn } from '@veeam-vspc/shared/vspc/helpers';
import { observer } from 'mobx-react-lite';
import { useTranslation } from 'react-i18next';

import type { HealthRun } from '#/core/api';

import { usePluginApi } from '#/core/api';
import { runStateText, runStatus, scoreChange, scoreStatus, signed } from '#/core/helpers';
import { DataTable, StatusCell } from '#/views/components';

export interface RunHistoryProps {
    backupServerUid: string;
    /** Changes when a new run ends, so that the list reads again. */
    version: string;
    onOpen: (runId: string) => void;
}

const Shown = 30;

/** The last health checks of the server, newest first, with the change of the score since the one before. */
export const RunHistory: React.FC<RunHistoryProps> = observer(({ backupServerUid, version, onOpen }) => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const { formats } = useGlobalAppData();
    const [runs, setRuns] = useState<HealthRun[]>([]);

    useEffect(() => {
        let active = true;

        api.getHealthRuns({ backupServerUid, limit: Shown + 1 })
            .then(page => active && setRuns(page.items))
            .catch(() => undefined); // the portal's error dialog has told the user

        return () => {
            active = false;
        };
    }, [api, backupServerUid, version]);

    const date = (run: HealthRun) => renderShortDateAndTimeForColumn(run.createdAt, formats.netShortDate, formats.netShortTime);

    return (
        <DataTable
            label={t($ => $.HISTORY)}
            columns={[
                { title: t($ => $.CHECKED_AT), numeric: false },
                { title: t($ => $.SCORE), numeric: false },
                { title: t($ => $.CHANGE), numeric: true },
                { title: t($ => $.CRITICAL), numeric: true },
                { title: t($ => $.WARNINGS), numeric: true },
                { title: t($ => $.TRIGGER), numeric: false },
            ]}
            rows={runs.slice(0, Shown).map((run, index) => [
                run.state === 'Completed' ? <LinkButton onClick={() => onOpen(run.id)}>{date(run)}</LinkButton> : date(run),
                <StatusCell
                    status={run.score === undefined ? runStatus(run.state) : scoreStatus(run)}
                    text={run.score === undefined ? runStateText(run.state, t) : t($ => $.SCORE_VALUE, { score: run.score })}
                    message={run.error}
                />,
                signed(scoreChange(runs, index)),
                run.criticals,
                run.warnings,
                run.trigger === 'Scheduled' ? t($ => $.TRIGGER_SCHEDULED) : t($ => $.TRIGGER_MANUAL),
            ])}
        />
    );
});
