import { Provider } from '@angular/core';
import { THEME_STYLESHEET_LOADER } from './app/core/theme/theme-stylesheet.loader';

/**
 * Global providers of the unit-test environment (angular.json → test.options.providersFile).
 * jsdom never loads stylesheets, so the theme stylesheet counts as already in place and ThemeService switches
 * `data-theme` synchronously. Specs of the loading itself provide their own loader.
 */
const testProviders: Provider[] = [{ provide: THEME_STYLESHEET_LOADER, useValue: { load: () => null } }];

export default testProviders;
