/** The `data-selector-id` of the parts of a page that a UI test looks for. It never carries a translated text. */
export const dataSelectors = {
    start: { menu: 'healthcheck-start-menu' },
    servers: { grid: 'healthcheck-servers-grid', run: 'healthcheck-servers-run', runAll: 'healthcheck-servers-run-all', open: 'healthcheck-servers-open' },
    dashboard: { root: 'healthcheck-dashboard', check: 'healthcheck-dashboard-check' },
    report: { root: 'healthcheck-report', finding: 'healthcheck-report-finding', concurrency: 'healthcheck-report-concurrency', history: 'healthcheck-report-history' },
} as const;
