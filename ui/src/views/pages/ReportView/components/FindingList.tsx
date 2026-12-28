import React from 'react';
import { designTokens, STACK_ALIGN, STACK_DIRECTION, STACK_GAP, StackView, Text, TEXT_WEIGHT } from '@veeam/components';
import { getStatusIcon } from '@veeam-vspc/shared/vspc/helpers';
import { useTranslation } from 'react-i18next';
import styled from 'styled-components';

import type { HealthFinding } from '#/core/api';

import { dataSelectors } from '#/core/constants';
import { categoryText, severityStatus, severityText } from '#/core/helpers';
import { TextWrap } from '#/views/components';

/** Enough to act on. The full list is in the data tab and in the exported report. */
const MaxObjects = 50;

const Item = styled.article`
    padding-bottom: ${designTokens.spacingM16.getVar()};
    border-bottom: 1px solid ${designTokens.colorStrokeDefaultDefault.getVar()};
`;

const Objects = styled.ul`
    margin: 0;
    padding-left: ${designTokens.spacingM16.getVar()};
    columns: 3 220px;
    overflow-wrap: anywhere;
`;

export const FindingList: React.FC<{ findings: HealthFinding[] }> = ({ findings }) => {
    const { t } = useTranslation();

    if (findings.length === 0) {
        return <Text>{t($ => $.NO_FINDINGS)}</Text>;
    }

    return findings.map(finding => (
        <Item
            key={finding.id}
            data-selector-id={dataSelectors.report.finding}
        >
            <StackView
                direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
                gap={STACK_GAP.s}
            >
                <StackView
                    gap={STACK_GAP.s}
                    align={STACK_ALIGN.center}
                >
                    {getStatusIcon(severityStatus(finding.severity))}
                    <TextWrap weight={TEXT_WEIGHT.semiBold}>{finding.title}</TextWrap>
                </StackView>
                <Text>{`${severityText(finding.severity, t)} · ${categoryText(finding.category, t)}`}</Text>
                <TextWrap>{finding.detail}</TextWrap>
                <TextWrap>{t($ => $.RECOMMENDATION, { text: finding.recommendation })}</TextWrap>
                {finding.objects.length > 0 && (
                    <Objects aria-label={t($ => $.AFFECTED_OBJECTS)}>
                        {finding.objects.slice(0, MaxObjects).map((item, index) => (
                            <li key={index}>
                                <TextWrap>{item.note ? `${item.name} (${item.note})` : item.name}</TextWrap>
                            </li>
                        ))}
                        {finding.objects.length > MaxObjects && (
                            <li>
                                <Text>{`+ ${finding.objects.length - MaxObjects}`}</Text>
                            </li>
                        )}
                    </Objects>
                )}
            </StackView>
        </Item>
    ));
};
