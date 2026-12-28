import React, { useEffect, useRef, useState } from 'react';
import {
    Combobox,
    CONTROL_WIDTH,
    INDENT,
    NOTEBAR_STATUS,
    STACK_ALIGN,
    STACK_DIRECTION,
    STACK_GAP,
    StackView,
    Text,
    TEXT_SIZE,
    TEXT_WEIGHT,
    TOOLBAR_ITEM_TYPE,
} from '@veeam/components';
import { ArrowDownload, Mail } from '@veeam/icons';
import { Heading, NoteBarSh, PortalSpinner, ToolbarSh, useGlobalAppData } from '@veeam-vspc/shared/components';
import { createAndDownloadFile, getStatusIcon, renderShortDateAndTimeForColumn, StatusTypes } from '@veeam-vspc/shared/vspc/helpers';
import { observer } from 'mobx-react-lite';
import { useTranslation } from 'react-i18next';

import type { HealthReport, KpiTone } from '#/core/api';

import { usePluginApi } from '#/core/api';
import { dataSelectors } from '#/core/constants';
import { categoryText, errorMessage, outcomeStatus, outcomeText, scoreStatus } from '#/core/helpers';
import { DataTable, PanelView, StatusCell, TextWrap } from '#/views/components';

import { ConcurrencyMap, FindingList, RunHistory } from './components';

export interface ReportViewProps {
    runId: string;
    onOpen: (runId: string) => void;
}

const toneStatus: Record<KpiTone, StatusTypes | undefined> = {
    Neutral: undefined,
    Good: StatusTypes.Success,
    Warning: StatusTypes.Warning,
    Critical: StatusTypes.Error,
};

/** The whole report on one page, in the order of reading: score, findings, checks, load of the week, collected data, history. */
export const ReportView: React.FC<ReportViewProps> = observer(({ runId, onOpen }) => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const { formats } = useGlobalAppData();
    const [report, setReport] = useState<HealthReport>();
    const parts = useRef<Record<string, HTMLElement | null>>({});
    const [busy, setBusy] = useState(false);
    const [note, setNote] = useState<{ status: NOTEBAR_STATUS; text: string }>();

    useEffect(() => {
        let active = true;

        api.getHealthReport(runId)
            .then(loaded => active && setReport(loaded))
            .catch(reason => active && setNote({ status: NOTEBAR_STATUS.error, text: errorMessage(reason, t($ => $.REQUEST_FAILED)) }));

        return () => {
            active = false;
        };
    }, [api, runId]);

    const act = (action: () => Promise<void>) => {
        setBusy(true);
        setNote(undefined);
        action()
            .catch(reason => setNote({ status: NOTEBAR_STATUS.error, text: errorMessage(reason, t($ => $.REQUEST_FAILED)) }))
            .finally(() => setBusy(false));
    };

    const download = (anonymized: boolean) =>
        act(() => api.exportHealthReport(runId, anonymized).then(file => void createAndDownloadFile(file.fileName, file.content)));

    const email = () =>
        act(() =>
            api
                .emailHealthReport(runId)
                .then(result => setNote({ status: result.succeeded ? NOTEBAR_STATUS.success : NOTEBAR_STATUS.warning, text: result.message ?? '' })),
        );

    const contents: { id: string; title: string; render: () => React.ReactNode }[] = !report
        ? []
        : [
              { id: 'findings', title: t($ => $.FINDINGS), render: () => <FindingList findings={report.findings} /> },
              {
                  id: 'checks',
                  title: t($ => $.CHECKS),
                  render: () => (
                      <>
                          <TextWrap>{t($ => $.CHECKS_HINT)}</TextWrap>
                          <DataTable
                              label={t($ => $.CHECKS)}
                              columns={[t($ => $.CHECK), t($ => $.CATEGORY), t($ => $.RESULT)].map(title => ({ title, numeric: false }))}
                              rows={report.checks.map(check => [
                                  check.title,
                                  categoryText(check.category, t),
                                  <StatusCell
                                      status={outcomeStatus(check.outcome)}
                                      text={outcomeText(check.outcome, t)}
                                  />,
                              ])}
                          />
                      </>
                  ),
              },
              ...(report.concurrency.length > 0
                  ? [{ id: 'concurrency', title: t($ => $.CONCURRENCY), render: () => <ConcurrencyMap days={report.concurrency} /> }]
                  : []),
              ...report.sections.map(section => ({
                  id: `section-${section.id}`,
                  title: section.title,
                  render: () => (
                      <>
                          {section.note && <TextWrap>{section.note}</TextWrap>}
                          <DataTable
                              label={section.title}
                              columns={section.columns}
                              rows={section.rows}
                          />
                      </>
                  ),
              })),
              ...(report.gaps.length > 0
                  ? [
                        {
                            id: 'gaps',
                            title: t($ => $.NOT_COLLECTED),
                            render: () => (
                                <>
                                    <TextWrap>{t($ => $.NOT_COLLECTED_HINT, { version: report.apiVersion })}</TextWrap>
                                    {report.gaps.map(gap => (
                                        <TextWrap key={gap.resource}>{`${gap.resource}: ${gap.reason}`}</TextWrap>
                                    ))}
                                </>
                            ),
                        },
                    ]
                  : []),
              {
                  id: 'history',
                  title: t($ => $.HISTORY),
                  render: () => (
                      <RunHistory
                          backupServerUid={report.run.backupServerUid}
                          version={runId}
                          onOpen={onOpen}
                      />
                  ),
              },
          ];

    return (
        <div data-selector-id={dataSelectors.report.root}>
            <ToolbarSh
                isAdaptiveLayoutEnabled
                items={[
                    { type: TOOLBAR_ITEM_TYPE.button, iconSrc: <ArrowDownload />, text: t($ => $.EXPORT_HTML), disabled: busy || !report, onClick: () => download(false) },
                    { type: TOOLBAR_ITEM_TYPE.button, iconSrc: <ArrowDownload />, text: t($ => $.EXPORT_ANONYMIZED), disabled: busy || !report, onClick: () => download(true) },
                    { type: TOOLBAR_ITEM_TYPE.button, iconSrc: <Mail />, text: t($ => $.EMAIL_REPORT), disabled: busy || !report, onClick: email },
                    { type: TOOLBAR_ITEM_TYPE.fillSpace },
                    {
                        type: TOOLBAR_ITEM_TYPE.customControl,
                        render: () => (
                            <Combobox
                                data={contents}
                                valueGetter={item => item.id}
                                textGetter={item => item.title}
                                placeholder={t($ => $.GO_TO_SECTION)}
                                onChange={id => id && parts.current[id]?.scrollIntoView({ behavior: 'smooth' })}
                                width={CONTROL_WIDTH.m}
                                accessibility={{ control: { ariaLabel: t($ => $.GO_TO_SECTION) } }}
                            />
                        ),
                    },
                ]}
            />

            {note && (
                <NoteBarSh status={note.status}>
                    <TextWrap>{note.text}</TextWrap>
                </NoteBarSh>
            )}
            {!report && !note && <PortalSpinner />}

            {report && (
                <PanelView>
                    <StackView
                        direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
                        gap={STACK_GAP.s}
                    >
                        <Heading
                            level={2}
                            trailer={INDENT.s}
                        >
                            {report.run.serverName}
                        </Heading>
                        <TextWrap>
                            {`${renderShortDateAndTimeForColumn(report.run.createdAt, formats.netShortDate, formats.netShortTime)} · ${t($ => $.REPORT_SUBTITLE, {
                                company: report.run.companyName || '-',
                                version: report.serverVersion,
                                days: report.windowDays,
                            })}`}
                        </TextWrap>
                    </StackView>

                    <StackView
                        gap={STACK_GAP.xl}
                        style={{ flexWrap: 'wrap' }}
                    >
                        {[
                            {
                                label: t($ => $.SCORE),
                                value: t($ => $.SCORE_VALUE, { score: report.run.score }),
                                note: `${t($ => $.CRITICAL)}: ${report.run.criticals} · ${t($ => $.WARNINGS)}: ${report.run.warnings}`,
                                status: scoreStatus(report.run),
                            },
                            ...report.kpis.map(kpi => ({ ...kpi, status: toneStatus[kpi.tone] })),
                        ].map(kpi => (
                            <StackView
                                key={kpi.label}
                                direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
                                gap={STACK_GAP.xs}
                            >
                                <Text>{kpi.label}</Text>
                                <StackView
                                    gap={STACK_GAP.s}
                                    align={STACK_ALIGN.center}
                                >
                                    {kpi.status && getStatusIcon(kpi.status)}
                                    <Text
                                        weight={TEXT_WEIGHT.semiBold}
                                        size={TEXT_SIZE.xl}
                                    >
                                        {kpi.value}
                                    </Text>
                                </StackView>
                                <Text size={TEXT_SIZE.s}>{kpi.note}</Text>
                            </StackView>
                        ))}
                    </StackView>

                    {contents.map(part => (
                        <section
                            key={part.id}
                            ref={element => {
                                parts.current[part.id] = element;
                            }}
                        >
                            <StackView
                                direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
                                gap={STACK_GAP.m}
                            >
                                <Heading level={2}>{part.title}</Heading>
                                {part.render()}
                            </StackView>
                        </section>
                    ))}
                </PanelView>
            )}
        </div>
    );
});
