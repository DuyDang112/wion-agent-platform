import { createRequire } from 'node:module';

const require = createRequire(new URL('../../../ControlPlane.Web/package.json', import.meta.url));
export const { chromium } = require('playwright-core');
