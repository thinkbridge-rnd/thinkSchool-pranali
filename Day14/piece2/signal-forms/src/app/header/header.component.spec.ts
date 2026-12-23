import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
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

  function type(id: string, value: string): void {
    const input = element().querySelector<HTMLInputElement>(`#${id}`);
    if (!input) throw new Error(`Missing #${id}`);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HeaderComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    fixture = TestBed.createComponent(HeaderComponent);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows a Sign in button, and the panel it controls exists while closed', () => {
    const signIn = button('Sign in');

    expect(signIn?.getAttribute('aria-expanded')).toBe('false');
    expect(signIn?.getAttribute('aria-controls')).toBe('sign-in-panel');
    expect(element().querySelector('#sign-in-panel')).not.toBeNull();
    expect(element().querySelector('#sign-in-email')).toBeNull();
  });

  it('opens the sign-in form when Sign in is pressed, and closes it when pressed again', () => {
    button('Sign in')?.click();
    fixture.detectChanges();

    expect(button('Hide sign in')?.getAttribute('aria-expanded')).toBe('true');
    expect(element().querySelector('#sign-in-email')).not.toBeNull();

    button('Hide sign in')?.click();
    fixture.detectChanges();

    expect(element().querySelector('#sign-in-email')).toBeNull();
  });

  it('closes the panel and shows the signed-in indicator after a successful sign-in', () => {
    button('Sign in')?.click();
    fixture.detectChanges();

    type('sign-in-email', 'user@example.com');
    type('sign-in-password', 'test-password');
    element().querySelector('form')?.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();

    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();

    expect(element().querySelector('#sign-in-email')).toBeNull();
    expect(element().querySelector('[role="status"]')?.textContent).toContain('Signed in');
    expect(button('Sign out')).toBeDefined();
    expect(button('Sign in')).toBeUndefined();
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
    expect(button('Sign in')?.getAttribute('aria-expanded')).toBe('false');
  });
});
