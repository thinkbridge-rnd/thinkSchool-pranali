import { environment } from '../../environments/environment';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import {
  catchError,
  finalize,
  map,
  mergeMap,
  Observable,
  of,
  shareReplay,
  switchMap,
  tap,
  throwError,
} from 'rxjs';
import { LoginRequest, RefreshTokenRequest, TokenResponse } from '../models/requests';

const AUTH_API_URL = `${environment.apiBaseUrl}/api/auth`;

// Both tokens of one sign-in. Kept in memory only.
interface Session {
  readonly accessToken: string;
  readonly refreshToken: string;
}

function isUnauthorized(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 401;
}

function toSession(tokens: TokenResponse): Session {
  return { accessToken: tokens.access_token, refreshToken: tokens.refresh_token };
}

// Keeps the access and refresh tokens in memory only. Nothing is written to localStorage or
// sessionStorage, so a page reload signs the user out.
//
// The backend rotates refresh tokens: each successful refresh revokes the token it used and
// returns a new pair. Reusing a revoked token makes the server revoke the whole login family,
// so this service never sends the same refresh token twice.
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  private readonly session = signal<Session | null>(null);
  readonly isSignedIn = computed(() => this.session() !== null);
  readonly accessToken = computed(() => this.session()?.accessToken ?? null);

  // Goes up when a sign-in starts or ends (login, sign-out, session cleared). Work that started
  // under an older value must not change the current session. A refresh does not change it.
  private generation = 0;

  // The refresh in progress. Every caller that gets a 401 at the same time shares it.
  private pendingRefresh: Observable<string> | null = null;

  // POST /api/auth/login. On success the new tokens replace any current session. The old session's
  // refresh token is revoked on the server, so it cannot be used anywhere else.
  login(email: string, password: string): Observable<void> {
    const body: LoginRequest = { email, password };
    return this.http.post<TokenResponse>(`${AUTH_API_URL}/login`, body).pipe(
      tap(tokens => {
        const previous = this.session();
        this.startSession(toSession(tokens));
        if (previous) {
          this.revoke(previous.refreshToken);
        }
      }),
      map(() => undefined),
    );
  }

  // Runs `send` with the current access token. If the API answers 401, one refresh is attempted
  // and `send` runs once more with the new access token. A second 401 ends the session.
  authorized<T>(send: (accessToken: string) => Observable<T>): Observable<T> {
    const started = this.generation;
    const current = this.session();
    if (current === null) {
      return throwError(() => new Error('Not signed in.'));
    }

    return send(current.accessToken).pipe(
      catchError((error: unknown): Observable<T> => {
        const latest = this.session();
        // Only a 401 within the same sign-in is retried, and only once.
        if (!isUnauthorized(error) || started !== this.generation || latest === null) {
          return throwError(() => error);
        }

        // Another request may already have refreshed the token. Use the new one without a second refresh.
        const token$ =
          latest.accessToken !== current.accessToken ? of(latest.accessToken) : this.refresh();

        return token$.pipe(
          switchMap(token => send(token)),
          catchError((retryError: unknown): Observable<T> => {
            if (isUnauthorized(retryError) && started === this.generation) {
              this.clearSession();
            }
            return throwError(() => retryError);
          }),
        );
      }),
    );
  }

  // POST /api/auth/refresh with the current refresh token. A refresh that is already running is
  // shared, so only one request is sent for several concurrent 401s.
  refresh(): Observable<string> {
    if (this.pendingRefresh) {
      return this.pendingRefresh;
    }

    const current = this.session();
    if (current === null) {
      return throwError(() => new Error('Not signed in.'));
    }

    const generation = this.generation;
    const body: RefreshTokenRequest = { refresh_token: current.refreshToken };

    const refresh$: Observable<string> = this.http
      .post<TokenResponse>(`${AUTH_API_URL}/refresh`, body)
      .pipe(
        mergeMap(tokens => {
          if (generation !== this.generation) {
            // Signed out or signed in again while this request ran. The new refresh token is
            // revoked on the server, and its access token is not handed to anyone.
            this.revoke(tokens.refresh_token);
            return throwError(() => new Error('The session ended during refresh.'));
          }
          this.session.set(toSession(tokens));
          return of(tokens.access_token);
        }),
        catchError((error: unknown): Observable<string> => {
          // 401: the refresh token is invalid, expired, revoked or reused. The session cannot continue.
          // Other errors (for example a network failure) keep the session so the user can try again.
          if (isUnauthorized(error) && generation === this.generation) {
            this.clearSession();
          }
          return throwError(() => error);
        }),
        finalize(() => {
          // Clear only our own entry. A refresh from a newer sign-in may already be pending.
          if (this.pendingRefresh === refresh$) {
            this.pendingRefresh = null;
          }
        }),
        shareReplay(1),
      );

    this.pendingRefresh = refresh$;
    return refresh$;
  }

  // Signs out. The tokens are cleared first, then the refresh token captured here is revoked on the
  // server. A failed logout request does not affect the local sign-out.
  signOut(): void {
    const current = this.session();
    this.clearSession();
    if (current) {
      this.revoke(current.refreshToken);
    }
  }

  // POST /api/auth/logout. Errors are ignored on purpose: the tokens have already been cleared locally.
  private revoke(refreshToken: string): void {
    const body: RefreshTokenRequest = { refresh_token: refreshToken };
    this.http.post<void>(`${AUTH_API_URL}/logout`, body).subscribe({ error: () => undefined });
  }

  private startSession(session: Session): void {
    this.generation++;
    this.pendingRefresh = null;
    this.session.set(session);
  }

  private clearSession(): void {
    this.generation++;
    this.pendingRefresh = null;
    this.session.set(null);
  }
}
