import { Component, inject, signal } from '@angular/core';
import { AuthService } from '../services/auth.service';
import { SignInComponent } from '../sign-in/sign-in.component';

@Component({
  selector: 'app-header',
  imports: [SignInComponent],
  templateUrl: './header.component.html',
  styleUrl: './header.component.css',
})
export class HeaderComponent {
  private readonly auth = inject(AuthService);

  protected readonly isSignedIn = this.auth.isSignedIn;
  // Whether the sign-in panel is open. It is a disclosure, not a modal dialog.
  protected readonly signInOpen = signal(false);

  protected toggleSignIn(): void {
    this.signInOpen.update(open => !open);
  }

  // Closes the panel once the sign-in succeeds.
  protected onSignedIn(): void {
    this.signInOpen.set(false);
  }

  // Clears both tokens from memory and asks the server to revoke the refresh token.
  protected signOut(): void {
    this.auth.signOut();
  }
}
