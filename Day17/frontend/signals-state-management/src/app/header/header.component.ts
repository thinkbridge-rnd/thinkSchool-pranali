import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../services/auth.service';

@Component({
  selector: 'app-header',
  imports: [RouterLink],
  templateUrl: './header.component.html',
  styleUrl: './header.component.css',
})
export class HeaderComponent {
  private readonly auth = inject(AuthService);

  protected readonly isSignedIn = this.auth.isSignedIn;

  // Clears both tokens from memory and asks the server to revoke the refresh token.
  protected signOut(): void {
    this.auth.signOut();
  }
}
