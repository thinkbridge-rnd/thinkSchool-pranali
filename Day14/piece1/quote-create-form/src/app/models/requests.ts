// Body of POST /api/auth/login. The backend binds Email and Password case-insensitively.
export interface LoginRequest {
  email: string;
  password: string;
}

// Body of POST /api/auth/refresh and POST /api/auth/logout.
// The backend maps refresh_token to RefreshTokenRequest.RefreshToken.
export interface RefreshTokenRequest {
  refresh_token: string;
}

// Response of POST /api/auth/login and POST /api/auth/refresh. expires_in is in seconds.
export interface TokenResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

// Body of POST /api/quotes. Values are sent as typed; the API trims them when saving.
export interface CreateQuoteRequest {
  author: string;
  text: string;
}
