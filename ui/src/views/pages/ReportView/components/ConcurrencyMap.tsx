import React from 'react';
import { designTokens, STACK_ALIGN, STACK_DIRECTION, STACK_GAP, StackView, Text } from '@veeam/components';
import { useTranslation } from 'react-i18next';
import styled from 'styled-components';

import { dataSelectors } from '#/core/constants';

const Hours = Array.from({ length: 24 }, (_, hour) => hour);

const Table = styled.table`
    border-collapse: collapse;

    th,
    td {
        min-width: 28px;
        height: 28px;
        padding: 0 ${designTokens.spacingXS4.getVar()};
        border: 1px solid ${designTokens.colorStrokeDefaultDefault.getVar()};
        text-align: center;
        font-weight: normal;
    }
`;

const Scroll = styled.div`
    overflow-x: auto;
`;

/** One hue, stronger with the count, and the number in the cell: the colour is never the only way to read it. */
const shade = (count: number, peak: number): React.CSSProperties =>
    count === 0
        ? {}
        : {
              backgroundColor: `color-mix(in srgb, ${designTokens.chartStatusGreenLevel1Default.getVar()} ${Math.round(12 + (count / peak) * 48)}%, transparent)`,
          };

export const ConcurrencyMap: React.FC<{ days: number[][] }> = ({ days }) => {
    const { t } = useTranslation();
    const names = [
        t($ => $.MONDAY),
        t($ => $.TUESDAY),
        t($ => $.WEDNESDAY),
        t($ => $.THURSDAY),
        t($ => $.FRIDAY),
        t($ => $.SATURDAY),
        t($ => $.SUNDAY),
    ];
    const peak = Math.max(1, ...days.flat());

    return (
        <StackView
            direction={STACK_DIRECTION.column} align={STACK_ALIGN.fill}
            gap={STACK_GAP.s}
        >
            <Text>{t($ => $.CONCURRENCY_HINT)}</Text>
            <Scroll>
                <Table
                    data-selector-id={dataSelectors.report.concurrency}
                    aria-label={t($ => $.CONCURRENCY)}
                >
                    <thead>
                        <tr>
                            <th aria-hidden />
                            {Hours.map(hour => (
                                <th
                                    key={hour}
                                    scope='col'
                                >
                                    <Text>{`${hour}`.padStart(2, '0')}</Text>
                                </th>
                            ))}
                        </tr>
                    </thead>
                    <tbody>
                        {days.map((hours, day) => (
                            <tr key={day}>
                                <th scope='row'>
                                    <Text>{names[day]}</Text>
                                </th>
                                {hours.map((count, hour) => (
                                    <td
                                        key={hour}
                                        style={shade(count, peak)}
                                    >
                                        <Text>{count === 0 ? '' : `${count}`}</Text>
                                    </td>
                                ))}
                            </tr>
                        ))}
                    </tbody>
                </Table>
            </Scroll>
        </StackView>
    );
};
