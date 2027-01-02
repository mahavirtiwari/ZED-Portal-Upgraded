import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withNavigationErrorHandler } from '@angular/router';
import { reloadOnStaleBuild } from './stale-build';
import { provideZedHttp } from '@zed/shared';
import { IssuedXsrfTokenExtractor, xsrfRetryInterceptor } from './xsrf-retry';
import { HttpXsrfTokenExtractor } from '@angular/common/http';
import { apiBaseInterceptor } from './api-base';
import { editGuardInterceptor } from './staff/edit-guard';
import { showAllInterceptor } from './staff/show-all';
import { adminPortalInterceptor } from './staff/admin-portal';
import { sessionExpiryInterceptor } from './session-expiry';
import { IdleSession } from './idle-session';
import { MaintenanceService, maintenanceInterceptor } from './maintenance';
import { BrandingService } from './branding';
import { routes } from './app.routes';
import { PublicLevels } from './msme/shared/levels';
import { PublicStates } from './msme/shared/states';
import { ContentService } from './content/content-text';
import { plainTextInterceptor, startTextBoxes } from './text-boxes/start';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // 2026-12-01: a screen whose script file is gone after a deployment loads in full instead of doing nothing (stale-build.ts).
    provideRouter(routes, withComponentInputBinding(), withNavigationErrorHandler((e) => { reloadOnStaleBuild(e); })),
    // 2026-12-04: the edit guard first (it reads the case's addresses before the base path is added; staff/edit-guard.ts).
    provideZedHttp([plainTextInterceptor, editGuardInterceptor, showAllInterceptor, adminPortalInterceptor, apiBaseInterceptor, xsrfRetryInterceptor, sessionExpiryInterceptor, maintenanceInterceptor]),
    // 2026-12-15: the token this portal's API issued last, not whichever same-named cookie comes first (xsrf-retry.ts).
    { provide: HttpXsrfTokenExtractor, useClass: IssuedXsrfTokenExtractor },
    // None of these holds up the start (2026-12-13: one initializer, in the same order, to keep the main bundle under 1 MB).
    provideAppInitializer(() => {
      // 2026-12-30: no text box takes emoji (rule 46), and the mic of every comment box (text-boxes/).
      void startTextBoxes(window);
      // 2027-01-02 (rule 104): signed out after 30 minutes without work.
      inject(IdleSession).start(window);
      // 2026-11-15: Maintenance mode: whether this portal is down.
      void inject(MaintenanceService).check();
      // 2026-11-15: the Admin's logos and colour theme (Branding).
      void inject(BrandingService).load();
      // The Admin's level names and logos (Certification Levels).
      // 2026-11-08: also every level, enabled or not (staff filters, menus and tables; levels the Admin added).
      const levels = inject(PublicLevels);
      void levels.load();
      void levels.loadAll();
      // 2026-11-19: the Admin's Texts and page wording (one api/content call): pages show their own wording until it arrives
      // (content/page-text.ts).
      inject(ContentService).preload();
    }),
    // The states of the LG Directory masters for the state drop-downs (waits at most 3 seconds, else the built-in list).
    provideAppInitializer(() => inject(PublicStates).load()),
  ],
};
