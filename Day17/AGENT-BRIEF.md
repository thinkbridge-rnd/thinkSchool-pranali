# Day 17 — Final Azure Static Web Apps Deployment

You are responsible for completing and verifying my Day17 deployment.

The assignment requires an Angular 21 application deployed to Azure Static Web Apps, communicating with my real Week-1 API through Managed Identity (no stored client secret), with a custom domain and Lighthouse score of at least 95.

I have already completed part of the implementation. Do not redesign or rebuild working components unnecessarily.

## 1. Existing Azure resources

Use these existing resources. Do not create duplicates.

- Subscription: Azure subscription 1
- Resource group: `thinkschool-rg`
- Region: `Central India`
- Container Apps environment: `thinkschool-env`
- Azure Container Registry: `acrquotesdm2k3v5dqmfv4.azurecr.io`
- Day17 backend: `ca-quotes-api17`
- Day17 backend URL:
  `https://ca-quotes-api17.politedesert-378fa018.centralindia.azurecontainerapps.io`
- Proxy Container App: `ca-quotes-proxy17`
- Proxy URL:
  `https://ca-quotes-proxy17.politedesert-378fa018.centralindia.azurecontainerapps.io`
- Static Web App: `swa-quotes-day17`
- Static Web App URL:
  `https://yellow-forest-033dfe900.5.azurestaticapps.net`
- Proxy Managed Identity: `id-quotes-proxy17`
- API app registration ID:
  `d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2`
- API application role: `Quotes.Write`
- Existing token version: 2

The `Quotes.Write` application role has already been created and assigned to the proxy identity.

## 2. Existing API and authentication

Our actual Day17 API is based on the Week-1 Quotes API.

Base URL:
`https://ca-quotes-api17.politedesert-378fa018.centralindia.azurecontainerapps.io`

Existing endpoints include:

- `GET /health`
- `GET /api/quotes?page=1&size=10`
- `GET /api/quotes/{id}`
- `POST /api/quotes`
- `DELETE /api/quotes/{id}`
- `POST /api/auth/login`
- `POST /api/auth/refresh`
- `POST /api/auth/logout`
- Existing collection endpoints.

Inspect the actual source code and preserve the real request and response contracts. Do not invent endpoint paths or JSON fields.

Authentication requirements:

1. Proxy-to-API communication must use the proxy's Managed Identity.
2. The proxy must request a token for the correct API audience.
3. The token must be obtained at runtime using Azure.Identity.
4. No client secret or stored Managed Identity token.
5. Preserve the existing user JWT login and refresh functionality.
6. Forward user JWTs unchanged for authenticated write operations.
7. Never expose the API JWT signing key to the proxy.
8. Verify the `Quotes.Write` role is actually present in the token and accepted by the API.

Do not claim that authentication works based only on a successful HTTP response. Verify the actual token-based authorization flow.

## 3. Project preservation

Our directory structure:

`Day16/` — original completed application.
`Day17/backend/` — existing deployed backend.
`Day17/frontend/signals-state-management/` — deployment copy of Day16.
`Day17/proxy/` — Managed Identity proxy.
`Day17/infra/` — Azure infrastructure.
`Day17/scripts/` — deployment scripts.

Strict rules:

- Never modify Day16.
- Never overwrite or modify the existing Day17 backend unless an actual assignment requirement makes it unavoidable and I approve it.
- Work only inside the Day17 frontend, proxy, infrastructure, scripts and workflow files.
- Preserve existing frontend authentication, guards, routing and tests.
- Do not delete tests to make builds pass.
- Do not introduce unnecessary dependencies or infrastructure.
- Do not create duplicate Azure resources.
- Use the existing Free Static Web Apps resource.

## 4. Current implementation status

Already completed:

- Day17 frontend copied from Day16.
- Original frontend authentication and tests preserved.
- 151 frontend tests passed.
- Angular production build succeeded.
- Production API address points to the proxy.
- Proxy built and pushed to ACR.
- Proxy Container App deployed.
- Static Web App resource created.
- Managed Identity created and assigned `Quotes.Write`.
- `/health/identity` returned:
  `{"apiStatus":400}`
- Proxy `GET /api/quotes?page=1&size=10` returned:
  `200 OK` and `[]`.

Important:
The Static Web App currently displays the default Azure placeholder page because the Angular application has not yet been uploaded.

The Angular build output is:

`Day17/frontend/signals-state-management/dist/quote-create-form/browser`

The existing deployment script creates Azure resources and deploys the proxy, but does not publish Angular.

Do not mistake the placeholder page for an Angular application failure.

## 5. Your tasks

### Task A — Finish frontend publishing

- Inspect the existing frontend build configuration.
- Verify the production build uses the proxy URL.
- Verify the output directory.
- Publish the Angular application to the existing Static Web App.
- Confirm the actual QuoteBook application appears at the existing SWA URL.

### Task B — Verify authentication and API integration

Test:

- Quote list loading.
- Quote detail loading.
- Login.
- Token refresh.
- Authenticated quote creation.
- Empty collection state.
- Invalid quote ID.
- API unavailable/error state.
- Unauthorized or invalid-token behaviour where relevant.

Verify that the proxy obtains a real Managed Identity token and that the API accepts it.

Do not create unnecessary database records during verification. Clean up any test records using existing supported functionality if required and approved.

### Task C — CI/CD

Inspect and complete:

`.github/workflows/day17-web.yml`

Configure GitHub authentication using OIDC where appropriate.

Do not store unnecessary Azure client secrets.

Ensure the workflow builds, tests and publishes the Angular application and deploys the proxy when appropriate.

Do not push to main without my explicit approval.

### Task D — Custom domain

Configure the custom domain on the existing Free Static Web App.

First identify the required DNS records.

Do not invent domain ownership or DNS settings. Wait for me to provide the domain and access to its DNS provider.

### Task E — Lighthouse

Run Lighthouse against the actual deployed application.

Target:

- Performance >=95
- Accessibility >=95
- Best Practices >=95
- SEO >=95

Report the actual measured results. Do not invent scores.

Fix only genuine performance or quality problems.

## 6. Required verification and documentation

Prepare a verification report containing:

1. Live Static Web App URL.
2. Actual Week-1 API base URL.
3. Actual endpoints exercised.
4. Managed Identity authentication evidence.
5. Confirmation that no client secret is stored in the repository or app settings.
6. Loading, empty, error and authentication states tested.
7. Actual Lighthouse scores.
8. One concrete bug or incorrect assumption you caught and corrected.
9. What would break if the API authentication configuration or endpoint contract changed.
10. CI/CD workflow and deployment evidence.

## 7. Working rules

I execute all terminal commands and Git operations myself.

You must:

- Never execute terminal commands.
- Never execute Git operations.
- Never deploy Azure resources without my explicit approval.
- Never push or commit.
- Clearly distinguish completed work from proposed work.
- Give me one actionable next step at a time.
- Explain failures before suggesting changes.
- Avoid repeated analysis of already verified components.
- Stop immediately if a change could affect Day16 or the existing backend.

## Starting instruction

First inspect the current Day17 deployment state and identify exactly what remains incomplete.

Do not modify files or execute commands yet.

Give me a concise status report and the single next action required to get the Angular application live.

Wait for my approval before making changes.
