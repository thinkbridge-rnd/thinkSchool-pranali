import { ApplicationConfig, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withComponentInputBinding, withViewTransitions } from '@angular/router';
import { authInterceptor } from './interceptors/auth.interceptor';
import { retryInterceptor } from './interceptors/retry.interceptor';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    // authInterceptor runs first (outer), so the token is read when the request is sent.
    // retryInterceptor repeats only GET requests, with the header that authInterceptor added.
    provideHttpClient(withInterceptors([authInterceptor, retryInterceptor])),
    // withComponentInputBinding passes the :id route parameter to the detail component's id input.
    // withViewTransitions animates route changes where the browser supports the View Transitions API.
    provideRouter(routes, withComponentInputBinding(), withViewTransitions()),
  ]
};
