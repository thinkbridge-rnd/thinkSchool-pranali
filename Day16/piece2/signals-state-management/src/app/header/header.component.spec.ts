import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { HeaderComponent } from './header.component';

const LOGIN_URL = 'http://localhost:5183/api/auth/login';
const LOGOUT_URL = 'http://localhost:5183/api/auth/logout';

describe('HeaderComponent', () => {
  let fixture: ComponentFixture<HeaderComponent>;
  let httpMock: HttpTestingController;
  let auth: AuthService;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(element().querySelectorAll('button')).find(
      b => b.textContent?.trim() === label,
    ) as HTMLButtonElement | undefined;

  const signInLink = (): HTMLAnchorElement | null =>
    element().querySelector<HTMLAnchorElement>('a[href="/login"]');

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HeaderComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    fixture = TestBed.createComponent(HeaderComponent);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows a Sign in link to /login while signed out', () => {
    expect(signInLink()?.textContent?.trim()).toBe('Sign in');
    expect(button('Sign out')).toBeUndefined();
  });

  it('shows the signed-in indicator and Sign out after sign-in, and no Sign in link', () => {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();

    expect(element().querySelector('[role="status"]')?.textContent).toContain('Signed in');
    expect(button('Sign out')).toBeDefined();
    expect(signInLink()).toBeNull();
  });

  it('Sign out clears both tokens, sends the refresh token to logout and shows Sign in again', () => {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();

    button('Sign out')?.click();
    fixture.detectChanges();

    const logout = httpMock.expectOne(LOGOUT_URL);
    expect(logout.request.body).toEqual({ refresh_token: 'test-refresh-token' });
    logout.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();

    expect(auth.isSignedIn()).toBe(false);
    expect(signInLink()?.textContent?.trim()).toBe('Sign in');
  });
});
