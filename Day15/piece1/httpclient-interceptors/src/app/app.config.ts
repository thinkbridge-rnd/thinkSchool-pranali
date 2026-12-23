import { ApplicationConfig, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { authInterceptor } from './interceptors/auth.interceptor';
import { retryInterceptor } from './interceptors/retry.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    // authInterceptor runs first (outer), so the token is read when the request is sent.
    // retryInterceptor repeats only GET requests, with the header that authInterceptor added.
    provideHttpClient(withInterceptors([authInterceptor, retryInterceptor])),
  ]
};
