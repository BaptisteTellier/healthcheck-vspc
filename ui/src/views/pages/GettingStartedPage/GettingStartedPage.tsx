import React, { useEffect, useState } from 'react';
import { Button, BUTTON_VIEW, INDENT, NOTEBAR_STATUS, STACK_ALIGN, STACK_DIRECTION, STACK_GAP, StackView, Text, TEXT_WEIGHT } from '@veeam/components';
import { FeatureToggle, GettingStartedList, Heading, NoteBarSh, PortalSpinner } from '@veeam-vspc/shared/components';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';

import type { PortalMenu } from '#/core/api';

import { pageAddress } from '#/configs/enums';
import { usePluginApi } from '#/core/api';
import { dataSelectors } from '#/core/constants';
import { errorMessage, publishPortalMenu } from '#/core/helpers';
import { PanelView, TextWrap } from '#/views/components';

/** What the plugin does, what each page is for, and which pages the main menu of the portal shows. */
export const GettingStartedPage: React.FC = () => {
    const { t } = useTranslation();
    const api = usePluginApi();
    const navigate = useNavigate();
    const [menu, setMenu] = useState<PortalMenu>();
    const [version, setVersion] = useState('');
    const [busy, setBusy] = useState(false);
    const [note, setNote] = useState<{ status: NOTEBAR_STATUS; text: string }>();

    const fail = (reason: unknown) => setNote({ status: NOTEBAR_STATUS.error, text: errorMessage(reason, t($ => $.REQUEST_FAILED)) });

    useEffect(() => {
        api.getPortalMenu()
            .then(loaded => {
                setMenu(loaded);
                publishPortalMenu(loaded);
            })
            .catch(fail);
        api.getAbout()
            .then(about => setVersion(about.version))
            .catch(() => undefined);
    }, [api]);

    const change = (current: PortalMenu, changes: Partial<PortalMenu>) => {
        setBusy(true);
        api.savePortalMenu({ ...current, ...changes })
            .then(saved => {
                setMenu(saved);
                publishPortalMenu(saved);
                setNote({ status: NOTEBAR_STATUS.success, text: t($ => $.PORTAL_MENU_SAVED) });
            })
            .catch(fail)
            .finally(() => setBusy(false));
    };

    const pages: { key: keyof PortalMenu; target: 'Servers' | 'Dashboard' | 'Report'; title: string; text: string }[] = [
        { key: 'servers', target: 'Servers', title: t($ => $.SERVERS_AND_SCHEDULE), text: t($ => $.STEP_SERVERS_TEXT) },
        { key: 'dashboard', target: 'Dashboard', title: t($ => $.DASHBOARD), text: t($ => $.STEP_DASHBOARD_TEXT) },
        { key: 'reports', target: 'Report', title: t($ => $.TENANT_REPORT), text: t($ => $.STEP_REPORT_TEXT) },
    ];

    return (
        <PanelView>
            <TextWrap>{t($ => $.INTRO)}</TextWrap>
            <TextWrap>{t($ => $.INTRO_READ_ONLY)}</TextWrap>
            <TextWrap>{t($ => $.INTRO_REQUIREMENTS)}</TextWrap>

            <GettingStartedList
                items={pages.map(({ target, title, text }) => ({
                    text: title,
                    textProps: { weight: TEXT_WEIGHT.semiBold },
                    content: (
                        <StackView
                            direction={STACK_DIRECTION.column}
                            gap={STACK_GAP.s}
                            align={STACK_ALIGN.fill}
                        >
                            <TextWrap>{text}</TextWrap>
                            <div>
                                <Button
                                    view={target === 'Servers' ? BUTTON_VIEW.primary : BUTTON_VIEW.secondary}
                                    onClick={() => void navigate(pageAddress(target, '/'))}
                                >
                                    {t($ => $.OPEN_PAGE, { page: title })}
                                </Button>
                            </div>
                        </StackView>
                    ),
                }))}
            />

            <Heading
                level={2}
                trailer={INDENT.s}
            >
                {t($ => $.PORTAL_MENU)}
            </Heading>
            <TextWrap>{t($ => $.PORTAL_MENU_HINT)}</TextWrap>
            {!menu && !note && <PortalSpinner />}
            {menu && (
                <div
                    data-selector-id={dataSelectors.start.menu}
                    style={{ maxWidth: 720 }}
                >
                    {pages.map(({ key, title }) => (
                        <FeatureToggle
                            key={key}
                            title={title}
                            titleLevel={3}
                            description={t($ => $.SHOW_IN_PORTAL_MENU)}
                            value={menu[key]}
                            disabled={busy}
                            onChange={value => change(menu, { [key]: value })}
                        />
                    ))}
                </div>
            )}
            {note && <NoteBarSh status={note.status}>{note.text}</NoteBarSh>}

            <Text>{t($ => $.PLUGIN_NAME_AND_VERSION, { version })}</Text>
            <TextWrap>{t($ => $.COMMUNITY_PROJECT)}</TextWrap>
        </PanelView>
    );
};
