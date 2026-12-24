Project: QuoteBook Angular frontend
Working copy: Day16/piece1/httpclient-interceptors
Backend: Existing Week-1 Quotes API at http://localhost:5183
Objective
Implement Angular routing, lazy loading, route parameters, an authentication guard, and native View Transitions using the existing QuoteBook frontend and its real backend API.

The task is to direct the coding agent, review its implementation like a junior developer's pull request, identify and correct a concrete mistake, and verify the result.
Existing API contract
Use the existing backend. Do not change it.

- List quotes: GET http://localhost:5183/api/quotes?page=1&size=...
- Get one quote: GET http://localhost:5183/api/quotes/{id}
- The quote identifier returned by the API is id (backend model property: Id, represented as id in the JSON response).
- The detail endpoint uses an integer route parameter.
  Use the existing QuoteService and existing API models. Do not invent another endpoint or rename the API contract.
  Required routes and behaviour

1. /quotes
   - Displays the existing quote list and create-quote experience.
   - Remains publicly accessible.
2. /quotes/:id
   - Displays the details for the quote identified by the route parameter.
   - Must be protected by a functional Angular authentication guard.
   - Must lazy-load the quote detail component using loadComponent().
   - Must read and validate the route id before making the API request.
   - Must handle invalid IDs, missing quotes, loading and API errors using the application's existing error-handling approach.
3. /login
   - Displays the existing sign-in experience.
   - Remains publicly accessible.
   - When a signed-out user is redirected here from a protected quote URL, preserve the intended internal return URL and navigate back to that quote after successful sign-in.
   - Reject unsafe or external return URLs and fall back to /quotes.
     Angular implementation requirements

- Use Angular Router and a central route configuration.
- Implement the guard as a functional CanActivateFn.
- Reuse the existing AuthService; do not introduce another authentication mechanism.
- Use withComponentInputBinding() to bind the route parameter to the detail component input where appropriate.
- Use withViewTransitions() for Angular's native View Transition support.
- Keep the detail component lazy-loaded. Do not eagerly import it into the route configuration.
- Keep the existing API service, interceptors, authentication behaviour and error handling.
- Keep the current list pagination behaviour, including its existing 11-item request/probe.
- Keep the implementation small and aligned with the existing project structure.
  Scope and constraints
- Work only in the independent Day 16 copy.
- Do not modify Day 15 or the Day 13 backend.
- Do not add animation, routing, authentication or state-management libraries.
- Do not add persistent token storage such as localStorage or sessionStorage.
- Avoid unnecessary abstractions, services, dependencies and refactoring.
- Do not change unrelated API behaviour or pagination.
- Do not run terminal commands, builds, tests or Git operations on my behalf.
- Do not stage, commit, push, create branches or create pull requests. I will perform all terminal and Git operations myself.
  Review and verification expectations
  Before implementation, inspect the existing frontend and report the relevant components, services, models, routes and API contract. After implementation, explain the changed files and show the actual route configuration, guard and lazy detail route.

I will review the diff and run the tests/build and browser checks myself. Do not claim that a test, build or browser scenario passed unless it has actually been run and its result is available.

The implementation must make it possible to verify:

- guard pass for an authenticated user;
- guard redirect for an unauthenticated user;
- return to the originally requested quote after sign-in;
- lazy detail chunk loading in the browser Network tab;
- invalid or missing route parameter handling;
- native View Transition behaviour, including reduced-motion preference.
