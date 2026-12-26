import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { LoginPageComponent } from './login-page.component';

describe('LoginPageComponent return URL', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'login', component: LoginPageComponent }]),
      ],
    });
  });

  // Opens /login with the given returnUrl, completes sign-in, and returns the address the page
  // navigated to. The spy is set after the harness navigates, so the test's own navigation is real.
  async function destinationFor(returnUrl: string | null): Promise<string> {
    const harness = await RouterTestingHarness.create();
    const url = returnUrl === null ? '/login' : `/login?returnUrl=${encodeURIComponent(returnUrl)}`;
    const page = await harness.navigateByUrl(url, LoginPageComponent);

    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    // The sign-in handler is protected; the test calls it as the sign-in form does after success.
    page['onSignedIn']();

    expect(navigate).toHaveBeenCalledTimes(1);
    return navigate.mock.calls[0][0] as string;
  }

  it.each([
    ['/quotes/1', '/quotes/1'],
    ['/quotes/1?source=dashboard', '/quotes/1?source=dashboard'],
    ['/quotes/42?source=dashboard&tab=notes', '/quotes/42?source=dashboard&tab=notes'],
    ['https://evil.example/quotes/1', '/quotes'],
    ['//evil.example', '/quotes'],
    ['/quotes/1/../../admin', '/quotes'],
    // Route segments are not ID-checked here: the quote detail page shows the invalid message.
    ['/quotes/abc', '/quotes/abc'],
    ['/quotes/10', '/quotes/10'],
    ['/quotes/0', '/quotes/0'],
    ['/quotes/000', '/quotes/000'],
    ['/quotes/007', '/quotes/007'],
    ['/quotes/200', '/quotes/200'],
    ['/quotes/2147483647', '/quotes/2147483647'],
    ['/quotes/2147483647?source=dashboard', '/quotes/2147483647?source=dashboard'],
    ['/quotes/2147483648', '/quotes/2147483648'],
    ['/quotes/9007199254740993', '/quotes/9007199254740993'],
    ['/quotes/' + '9'.repeat(30), '/quotes/' + '9'.repeat(30)],
    ['/quotes/abc?source=dashboard', '/quotes/abc?source=dashboard'],
    // Path traversal and malformed segments fall back to /quotes.
    ['/quotes/..', '/quotes'],
    ['/quotes/.', '/quotes'],
    ['/quotes/%2e%2e', '/quotes'],
    ['/quotes/', '/quotes'],
    ['/quotes/1%2F..%2Fadmin', '/quotes'],
    ['/quotes/1#section', '/quotes'],
    ['/admin', '/quotes'],
  ])('after sign-in, returnUrl "%s" leads to "%s"', async (returnUrl, expected) => {
    expect(await destinationFor(returnUrl)).toBe(expected);
  });

  it('goes to /quotes when there is no returnUrl', async () => {
    expect(await destinationFor(null)).toBe('/quotes');
  });
});
