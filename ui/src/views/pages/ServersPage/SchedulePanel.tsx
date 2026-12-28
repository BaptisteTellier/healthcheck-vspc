import React, { useEffect, useState } from 'react';
import {
    Checkbox,
    Combobox,
    CONTROL_WIDTH,
    FieldLayout,
    FormLayout,
    INDENT,
    NOTEBAR_STATUS,
    NumberInput,
    TextInput,
    TOOLBAR_ITEM_TYPE,
} from '@veeam/components';
import { Mail } from '@veeam/icons';
import { Heading, NoteBarSh, PortalSpinner, ToolbarSh } from '@veeam-vspc/shared/components';
import { useTranslation } from 'react-i18next';

import type { EmailMode, NotificationCapabilities, PluginSettings, ScheduleMode, WeekDay } from '#/core/api';

import { usePluginApi } from '#/core/api';
import { errorMessage } from '#/core/helpers';
import { PanelView, TextWrap } from '#/views/components';

const Hours = Array.from({ length: 24 }, (_, hour) => hour);

/** The schedule, the content of the reports, the alarms and the e-mail. */
export const SchedulePanel: React.FC = () => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const [settings, setSettings] = useState<PluginSettings>();
    const [capabilities, setCapabilities] = useState<NotificationCapabilities>();
    const [busy, setBusy] = useState(false);
    const [note, setNote] = useState<{ status: NOTEBAR_STATUS; text: string }>();

    const fail = (reason: unknown) => setNote({ status: NOTEBAR_STATUS.error, text: errorMessage(reason, t($ => $.REQUEST_FAILED)) });

    useEffect(() => {
        api.getSettings().then(setSettings).catch(fail);
        // Separate: the settings are usable while the notification service of VSPC is not.
        api.getEmailCapabilities()
            .then(setCapabilities)
            .catch(() => undefined);
    }, [api]);

    if (!settings) {
        return note ? <NoteBarSh status={note.status}>{note.text}</NoteBarSh> : <PortalSpinner />;
    }

    const change = (changes: Partial<PluginSettings>) => setSettings({ ...settings, ...changes });

    const save = () => {
        setBusy(true);
        api.saveSettings(settings)
            .then(saved => {
                setSettings(saved);
                setNote({ status: NOTEBAR_STATUS.success, text: t($ => $.SETTINGS_SAVED) });
            })
            .catch(fail)
            .finally(() => setBusy(false));
    };

    const sendTest = () => {
        setBusy(true);
        api.sendTestEmail()
            .then(result => setNote({ status: result.succeeded ? NOTEBAR_STATUS.success : NOTEBAR_STATUS.warning, text: result.message ?? '' }))
            .catch(fail)
            .finally(() => setBusy(false));
    };

    const schedules: { id: ScheduleMode; text: string }[] = [
        { id: 'Disabled', text: t($ => $.SCHEDULE_DISABLED) },
        { id: 'Daily', text: t($ => $.SCHEDULE_DAILY) },
        { id: 'Weekly', text: t($ => $.SCHEDULE_WEEKLY) },
    ];
    const days: { id: WeekDay; text: string }[] = [
        { id: 'Monday', text: t($ => $.MONDAY) },
        { id: 'Tuesday', text: t($ => $.TUESDAY) },
        { id: 'Wednesday', text: t($ => $.WEDNESDAY) },
        { id: 'Thursday', text: t($ => $.THURSDAY) },
        { id: 'Friday', text: t($ => $.FRIDAY) },
        { id: 'Saturday', text: t($ => $.SATURDAY) },
        { id: 'Sunday', text: t($ => $.SUNDAY) },
    ];
    const emails: { id: EmailMode; text: string }[] = [
        { id: 'Never', text: t($ => $.EMAIL_NEVER) },
        { id: 'OnProblems', text: t($ => $.EMAIL_ON_PROBLEMS) },
        { id: 'Always', text: t($ => $.EMAIL_ALWAYS) },
    ];

    const numberField = (key: 'windowDays' | 'keepReports' | 'repositoryWarningPercent' | 'repositoryCriticalPercent', min: number, max: number) => (
        <NumberInput
            value={settings[key]}
            minValue={min}
            maxValue={max}
            // An empty field is 0, which the service refuses with the range in its message.
            onChange={value => change({ [key]: value ?? 0 })}
        />
    );

    return (
        <PanelView>
            <Heading
                level={2}
                trailer={INDENT.s}
            >
                {t($ => $.SCHEDULE)}
            </Heading>
            <FormLayout>
                <FieldLayout label={t($ => $.SCHEDULE)}>
                    <Combobox
                        data={schedules}
                        valueGetter={item => item.id}
                        textGetter={item => item.text}
                        value={settings.schedule}
                        onChange={schedule => schedule && change({ schedule })}
                    />
                </FieldLayout>
                {settings.schedule === 'Weekly' && (
                    <FieldLayout label={t($ => $.SCHEDULE_DAY)}>
                        <Combobox
                            data={days}
                            valueGetter={item => item.id}
                            textGetter={item => item.text}
                            value={settings.scheduleDay}
                            onChange={scheduleDay => scheduleDay && change({ scheduleDay })}
                        />
                    </FieldLayout>
                )}
                {settings.schedule !== 'Disabled' && (
                    <FieldLayout
                        label={t($ => $.SCHEDULE_HOUR)}
                        helpText={t($ => $.SCHEDULE_HOUR_HINT, { zone: settings.serverTimeZone ?? '' })}
                    >
                        <Combobox
                            data={Hours}
                            valueGetter={hour => hour}
                            textGetter={hour => `${`${hour}`.padStart(2, '0')}:00`}
                            value={settings.scheduleHour}
                            onChange={scheduleHour => scheduleHour !== undefined && change({ scheduleHour })}
                        />
                    </FieldLayout>
                )}
            </FormLayout>

            <Heading
                level={2}
                trailer={INDENT.s}
            >
                {t($ => $.REPORT_CONTENT)}
            </Heading>
            <FormLayout>
                <FieldLayout
                    label={t($ => $.DAYS_COVERED)}
                    helpText={t($ => $.DAYS_COVERED_HINT)}
                >
                    {numberField('windowDays', 1, 30)}
                </FieldLayout>
                <FieldLayout label={t($ => $.KEEP_REPORTS)}>{numberField('keepReports', 1, 365)}</FieldLayout>
                <FieldLayout label={t($ => $.REPOSITORY_WARNING_PERCENT)}>{numberField('repositoryWarningPercent', 1, 99)}</FieldLayout>
                <FieldLayout label={t($ => $.REPOSITORY_CRITICAL_PERCENT)}>{numberField('repositoryCriticalPercent', 1, 100)}</FieldLayout>
            </FormLayout>

            <Heading
                level={2}
                trailer={INDENT.s}
            >
                {t($ => $.ALARMS)}
            </Heading>
            <Checkbox
                checked={settings.raiseAlarms}
                onChange={raiseAlarms => change({ raiseAlarms })}
            >
                {t($ => $.RAISE_ALARMS)}
            </Checkbox>

            <Heading
                level={2}
                trailer={INDENT.s}
            >
                {t($ => $.EMAIL_SETTINGS)}
            </Heading>
            {/* Each reason is fixed in another place of the portal, so each is named. */}
            {capabilities && !capabilities.canSend && (
                <NoteBarSh status={NOTEBAR_STATUS.warning}>
                    {!capabilities.smtpConfigured
                        ? t($ => $.SMTP_NOT_CONFIGURED)
                        : !capabilities.senderConfigured
                          ? t($ => $.SENDER_NOT_CONFIGURED)
                          : t($ => $.NOTIFICATIONS_DISABLED)}
                </NoteBarSh>
            )}
            <FormLayout>
                <FieldLayout label={t($ => $.EMAIL_MODE)}>
                    <Combobox
                        data={emails}
                        valueGetter={item => item.id}
                        textGetter={item => item.text}
                        value={settings.email}
                        onChange={email => email && change({ email })}
                        width={CONTROL_WIDTH.l}
                    />
                </FieldLayout>
                <FieldLayout
                    label={t($ => $.NOTIFICATION_ADDRESS)}
                    helpText={t($ => $.NOTIFICATION_ADDRESS_HINT)}
                >
                    <TextInput
                        value={settings.notificationAddress ?? ''}
                        onChange={notificationAddress => change({ notificationAddress })}
                    />
                </FieldLayout>
            </FormLayout>

            <ToolbarSh
                isAdaptiveLayoutEnabled
                items={[
                    { type: TOOLBAR_ITEM_TYPE.button, text: t($ => $.SAVE), disabled: busy, onClick: save },
                    { type: TOOLBAR_ITEM_TYPE.separator },
                    {
                        type: TOOLBAR_ITEM_TYPE.button,
                        iconSrc: <Mail />,
                        text: t($ => $.SEND_TEST_NOTIFICATION),
                        disabled: busy || !capabilities?.canSend,
                        onClick: sendTest,
                    },
                ]}
            />
            {note && (
                <NoteBarSh status={note.status}>
                    <TextWrap>{note.text}</TextWrap>
                </NoteBarSh>
            )}
        </PanelView>
    );
};
