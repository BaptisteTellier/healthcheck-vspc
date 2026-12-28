import React, { useState } from 'react';
import { STACK_ALIGN, STACK_DIRECTION, STACK_GAP, StackView, TabBar } from '@veeam/components';
import { useTranslation } from 'react-i18next';

import { SchedulePanel } from './SchedulePanel';
import { ServerGrid } from './ServerGrid';

/** Which backup servers are analyzed, when, and who hears about the result. */
export const ServersPage: React.FC = () => {
    const { t } = useTranslation();
    const [tab, setTab] = useState<'servers' | 'schedule'>('servers');

    return (
        <StackView
            direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
            gap={STACK_GAP.m}
            style={{ height: '100%' }}
        >
            <TabBar
                items={[
                    { title: t($ => $.SERVERS), active: tab === 'servers', onClick: () => setTab('servers') },
                    { title: t($ => $.SCHEDULE_AND_NOTIFICATIONS), active: tab === 'schedule', onClick: () => setTab('schedule') },
                ]}
            />
            {tab === 'servers' ? <ServerGrid /> : <SchedulePanel />}
        </StackView>
    );
};
