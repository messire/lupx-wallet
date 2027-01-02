import { defineConfig } from '@playwright/test';
export default defineConfig({
  testDir: '.',
  testMatch: /.*\.pwa\.spec\.ts/,
  workers: 1,
  reporter: [['list']],
  outputDir: '/tmp/v166pwa/pw-out',
  timeout: 120_000,
  use: { baseURL: 'http://localhost:4200', trace: 'retain-on-failure' },
});
