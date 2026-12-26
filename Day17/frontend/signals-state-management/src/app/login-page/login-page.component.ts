import { Component, inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { SignInComponent } from '../sign-in/sign-in.component';

// /quotes/<segment>, optionally followed by ?query. The segment is one non-empty part of the path:
// no slash, backslash, '?', '#', '%' or whitespace. The ID itself is checked by the quote detail page.
const SAFE_RETURN_URL = /^\/quotes\/([^/\\?#%\s]+)(\?[^#\s]*)?$/;
const FALLBACK_URL = '/quotes';

// The /login page. It shows the existing sign-in form and, after a successful sign-in, returns the
// user to the page the guard stopped, or to the list.
@Component({
  selector: 'app-login-page',
  imports: [SignInComponent],
  templateUrl: './login-page.component.html',
  styleUrl: './login-page.component.css',
})
export class LoginPageComponent {
  private readonly router = inject(Router);
  private readonly returnUrl = inject(ActivatedRoute).snapshot.queryParamMap.get('returnUrl');

  protected onSignedIn(): void {
    void this.router.navigateByUrl(this.safeReturnUrl());
  }

  // Accepts only an internal quote detail address: /quotes/<segment>, with an optional query string.
  // The pattern is anchored at both ends, so an external address (https://...), a protocol-relative
  // address (//host) and a path with extra slashes such as /quotes/1/../x cannot match.
  // The segment is not checked as an ID here; that is the quote detail page's job.
  private safeReturnUrl(): string {
    const url = this.returnUrl;
    const match = url === null ? null : SAFE_RETURN_URL.exec(url);
    if (url === null || match === null) {
      return FALLBACK_URL;
    }
    // "." and ".." are path traversal, even when they are the only segment.
    const segment = match[1];
    return segment === '.' || segment === '..' ? FALLBACK_URL : url;
  }
}
