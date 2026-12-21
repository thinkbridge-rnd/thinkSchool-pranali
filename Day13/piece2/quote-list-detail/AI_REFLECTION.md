# AI Reflection: Quote List and Detail (Day 13, Piece 2)

**Draft.** Written for the project owner to edit and submit.

## How Claude was used

Claude (the AI coding agent) was used in phases. Each phase had its own scope, and the owner approved each one before the next started. Claude was asked to inspect code, propose changes, and then make only the approved changes. The owner ran every command: install, build, test and the browser checks. Claude did not run anything.

The phases were: 0. Inspect the copied project and the backend contract, then propose a plan.

1. The model and the HTTP service.
2. The list component.
3. The detail component, with the list connected to it through the parent.
4. Unit tests.
5. Documentation.

## What I reviewed rather than accepted

- **The backend contract.** Before any frontend code, I asked for the route of the single-quote endpoint to be confirmed from the backend source. The result was `GET /api/quotes/{id}`, with `404` for a missing quote. I did not accept an endpoint name without checking it.
- **The state approach.** I chose one state value for the detail (loading, success, not found, error, no selection) instead of several separate signals. That reduced the number of places a value could go out of step.
- **The race-condition approach.** I approved `switchMap()` after checking why it was the right operator, and why `mergeMap()` and `concatMap()` were not.
- **Scope.** I asked for the author filter, localStorage and the earlier Piece 1 logic to be removed from Piece 2, because the brief did not ask for them.
- **Build errors.** When the production build failed, I asked for the errors to be fixed with a stated root cause and a fix for each. I then checked that the fix kept the five states and the `switchMap()` behaviour.
- **The tests.** I asked for a statement of exactly what the race-condition test proves and what it does not.

## NgRx: considered and rejected

Claude proposed evaluating NgRx for shared state. It listed the benefits (a central store, devtools, replay) and the costs (more files, more ceremony, harder tests, harder to explain). The conclusion was that this app has one selected id and one detail request, used by two components. Signals and `inject()` were enough. I rejected NgRx on that basis. This was a decision to avoid unnecessary complexity, not a bug fix.

## Build errors in the first detail component

The first version of the detail component did not compile. The build reported three TypeScript errors:

1. The `toSignal()` call with an initial value did not match the expected overload.
2. The template treated the state value as possibly `undefined`.
3. The template could not see the `quote` field in the success branch.

**This was a mistake in Claude's code.** The problem was in the code Claude generated in Phase 3, not in the framework or in my instructions. The build caught it. Claude did not catch it during its own review. The fix was to type the observable and the initial value explicitly, and to use an `@if` check for the success state. The build passed after the fix.

I also saw errors involving `App.selectedId` and the `app-quote-detail` import during an earlier compile. They did not appear in the final build, and I did not change the parent component for them.

## What I learned

**About testing.** The tests use `HttpTestingController`, so each test controls the response and its timing. A cancelled request cannot be answered afterwards, so a race test can prove that the first request was cancelled. It cannot prove that a late reply would be ignored. I needed to be clear about that limit when writing the documentation.

**About `switchMap()`.** It keeps only the latest inner observable and cancels the previous one. That is the right behaviour when only the latest selection matters. Choosing it means knowing what each alternative does with older responses.

**About the review process.** Reading the code against the brief found an endpoint question before any frontend code was written. A build and a test run found the compile errors. Both steps were needed.

# AI Reflection – Day 13 Task 2

Working on this task helped me understand how to build Angular components using a real backend API rather than working with static or mock data. I used Claude Code as an assistant to develop the Quote List and Detail application, but I reviewed the proposed implementation and verified the changes myself.

One of the main things I learned was how to use Angular Signals to manage component state. I understood how the parent component can maintain the selected quote ID and pass it to child components using signal inputs and outputs. I also learned how `inject()` simplifies dependency injection and how a service keeps API communication separate from component logic.

Another important concept was `switchMap()`. It helped me understand how to handle changing requests when a user selects different quotes quickly. The previous request is unsubscribed when a new selection is made, preventing an older response from updating the latest detail state.

I also identified a concrete mistake in the AI-generated code. During the detail component implementation, the initial code produced TypeScript errors related to `toSignal()` type inference and template type narrowing. The build caught these issues, and Claude corrected the implementation. This reminded me that AI-generated code should never be accepted without reviewing and validating it.

I also considered whether NgRx would be useful for managing application state. After reviewing the requirements, I decided it was unnecessary because the application only needed to manage a small amount of state across two components. Angular Signals provided a simpler solution.

I personally ran the application, executed the unit tests, and checked the production build. All 20 unit tests passed, and the production build completed successfully. I also manually checked the list, selection, and API error scenarios.

Overall, this task improved my understanding of standalone components, Signals, RxJS, HTTP services, component communication, and unit testing. More importantly, it taught me to treat AI as a development assistant rather than blindly trusting its output. Reviewing the code, understanding the decisions, and verifying the final result are still my responsibility.
