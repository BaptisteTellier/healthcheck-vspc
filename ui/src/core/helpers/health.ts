import { StatusTypes } from '@veeam-vspc/shared/vspc/helpers';

import type { TFunction } from 'i18next';

import type { CheckOutcome, FindingCategory, FindingSeverity, HealthRun, HealthRunState } from '#/core/api';

/** A value that a newer service adds fails the build here, instead of showing an empty cell. */
const unknownValue = (value: never): never => {
    throw new Error(`Unknown value: ${String(value)}`);
};

export const isOpen = (run?: HealthRun): boolean => run?.state === 'Queued' || run?.state === 'Running';

/** The status of a completed run: a critical finding is an error whatever the score says. */
export const scoreStatus = (run: Pick<HealthRun, 'criticals' | 'warnings'>): StatusTypes =>
    run.criticals > 0 ? StatusTypes.Error : run.warnings > 0 ? StatusTypes.Warning : StatusTypes.Success;

export const runStatus = (state: HealthRunState): StatusTypes => {
    switch (state) {
        case 'Queued':
            return StatusTypes.Pending;
        case 'Running':
            return StatusTypes.Running;
        case 'Completed':
            return StatusTypes.Success;
        case 'Failed':
            return StatusTypes.Error;
        default:
            return unknownValue(state);
    }
};

export const runStateText = (state: HealthRunState, t: TFunction): string => {
    switch (state) {
        case 'Queued':
            return t($ => $.RUN_QUEUED);
        case 'Running':
            return t($ => $.RUN_RUNNING);
        case 'Completed':
            return t($ => $.SUCCESS);
        case 'Failed':
            return t($ => $.RUN_FAILED);
        default:
            return unknownValue(state);
    }
};

export const severityStatus = (severity: FindingSeverity): StatusTypes => {
    switch (severity) {
        case 'Critical':
            return StatusTypes.Error;
        case 'Warning':
            return StatusTypes.Warning;
        case 'Info':
            return StatusTypes.Info;
        default:
            return unknownValue(severity);
    }
};

export const severityText = (severity: FindingSeverity, t: TFunction): string => {
    switch (severity) {
        case 'Critical':
            return t($ => $.CRITICAL);
        case 'Warning':
            return t($ => $.WARNING);
        case 'Info':
            return t($ => $.INFO);
        default:
            return unknownValue(severity);
    }
};

export const outcomeStatus = (outcome: CheckOutcome): StatusTypes => {
    switch (outcome) {
        case 'Passed':
            return StatusTypes.Success;
        case 'Failed':
            return StatusTypes.Warning;
        case 'NotEvaluated':
            return StatusTypes.NotSet;
        default:
            return unknownValue(outcome);
    }
};

export const outcomeText = (outcome: CheckOutcome, t: TFunction): string => {
    switch (outcome) {
        case 'Passed':
            return t($ => $.CHECK_PASSED);
        case 'Failed':
            return t($ => $.FINDING);
        case 'NotEvaluated':
            return t($ => $.CHECK_NOT_EVALUATED);
        default:
            return unknownValue(outcome);
    }
};

export const categoryText = (category: FindingCategory, t: TFunction): string => {
    switch (category) {
        case 'BackupServer':
            return t($ => $.CATEGORY_BACKUP_SERVER);
        case 'License':
            return t($ => $.CATEGORY_LICENSE);
        case 'Infrastructure':
            return t($ => $.CATEGORY_INFRASTRUCTURE);
        case 'Repositories':
            return t($ => $.CATEGORY_REPOSITORIES);
        case 'Jobs':
            return t($ => $.CATEGORY_JOBS);
        case 'Security':
            return t($ => $.CATEGORY_SECURITY);
        default:
            return unknownValue(category);
    }
};

/**
 * The change of the score since the run before, for a list that is newest first. A failed run has no score, so the
 * comparison is with the last one that has. The oldest run of the list has nothing to compare with.
 */
export const scoreChange = (runs: readonly HealthRun[], index: number): number | undefined => {
    const current = runs[index];
    const previous = runs.slice(index + 1).find(run => run.backupServerUid === current.backupServerUid && run.score !== undefined);

    return current.score === undefined || previous?.score === undefined ? undefined : current.score - previous.score;
};

export const signed = (change?: number): string => (change === undefined ? '-' : change > 0 ? `+${change}` : `${change}`);
