/** @type {import('@stryker-mutator/api/core').PartialStrykerOptions} */
export default {
  packageManager: 'npm',
  testRunner: 'vitest',
  vitest: {
    configFile: 'vitest.config.mjs'
  },
  coverageAnalysis: 'perTest',
  mutate: [
    'sut/interior-oracles.js',
    'sut/fence-termination.js',
    'sut/unity-realistic-lots-apron-math.js:286-495'
  ],
  reporters: ['clear-text', 'progress', 'json'],
  jsonReporter: {
    fileName: '../../../artifacts/orch-mutation/js-oracles/reports/mutation-report.json'
  },
  tempDirName: '.stryker-tmp',
  cleanTempDir: true,
  concurrency: 6,
  thresholds: {
    high: 85,
    low: 70,
    break: null
  }
};
