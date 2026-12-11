# Day 5 – Piece 7: End-to-End Smoke Tests (Postman → Azure)

## Objective

Prove the deployed Quotes API works end to end in Azure Container Apps:
- health;
- anonymous reads;
- login;
- creating, reading and deleting a quote;
- collections;
- refresh-token rotation;
- logout.

Along the way, record the fragile points found in the deployment.

## Target

| Item | Value |
|---|---|
| API URL | `https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io` |
| Container App | `ca-quotes-api` (resource group `thinkschool-rg`, Central India) |
| Image | Piece 4 deployment (`Day5/piece4`), built from `Day5/piece2/QuotesApi` |
| Database | SQLite at `/tmp/quotes.db` inside the container |
| Tool | Postman, collection variables `baseUrl`, `accessToken`, `refreshToken` |

**Prerequisite:** the app has no register endpoint, so users are created only at startup from `Seed:Email` and `Seed:Password`. A seed user was therefore configured on the Container App before the run. Test 5 returning 200 shows the user existed. The test user's email and password are not reproduced here.

## Results

"Actual" is the status observed during the manual Postman run. The exported collection contains no saved responses (see [Evidence](#evidence)), so these values are recorded from the run itself, not from the export.

| # | Method and endpoint | Purpose | Expected | Actual | Result |
|---|---|---|---|---|---|
| 1 | `GET /health` | Availability (cold start) | 200 | 200 | PASS |
| 2 | `GET /api/quotes?page=1&size=10` | Anonymous paginated read | 200 | 200 | PASS |
| 3 | `GET /api/quotes` (no `page`/`size`) | Negative test: missing pagination | 400 | 400 | PASS |
| 4 | `POST /api/auth/login` (wrong password) | Negative test: invalid credentials | 401 | 401 | PASS |
| 5 | `POST /api/auth/login` | Valid login; script stores both tokens | 200 | 200 | PASS |
| 6 | `POST /api/quotes` (no token) | Negative test: unauthenticated write | 401 | 401 | PASS |
| 7 | `POST /api/quotes` (Bearer) | Create quote | 201 | 201 | PASS |
| 8 | `GET /api/quotes/1` | Read created quote | 200 | 200 | PASS |
| 9 | `GET /api/quotes?page=1&size=10` | Quote appears in list | 200 | 200 | PASS |
| 10 | `POST /api/collections` (`ownerId: 1`) | Create collection | 200 | 200 | PASS |
| 11 | `POST /api/collections/{id}/items` | Add quote to collection | 200 | 200 | PASS |
| 12 | `DELETE /api/collections/{id}/items/{quoteId}` | Remove quote from collection | 204 | 204 | PASS |
| 13 | `POST /api/auth/refresh` | Rotate refresh token | 200 | 200 | PASS |
| 14 | `POST /api/auth/refresh` (old token) | Negative test: reuse of a rotated token | 401 | 401 | PASS |
| 15 | `DELETE /api/quotes/1` (Bearer) | Delete own quote | 204 | 204 | PASS |
| 16 | `GET /api/quotes/1` | Deleted quote is gone | 404 | **Needs verification** | **Needs verification** |
| 17 | `POST /api/auth/logout` | Revoke refresh token | 204 | 204 | PASS |

**Summary:**
- 16 of 17 tests passed.
- Test 16 is not in the exported collection, and no separate result for it was recorded. It must be re-run before it can be marked PASS.

## Authentication and token rotation

- **Login (test 5)** returns `access_token` (JWT, 15 min), `refresh_token` and `expires_in`. A Postman test script stores the two tokens in `accessToken` and `refreshToken`.
- **Authorization:**
  - Writes on quotes need `Authorization: Bearer {{accessToken}}` and the `quotes.write` scope, which the seed user receives by default.
  - Without a token the API returns **401** (test 6).
  - Deleting a quote also checks ownership: only the user who created it can delete it.
- **Refresh (test 13):**
  - The body field is `refresh_token`, set by `[JsonPropertyName]` on `RefreshTokenRequest`; `refreshToken` is **not** bound.
  - The call returns a new token pair and revokes the old refresh token.
- **Reuse detection (test 14):**
  - Sending the old refresh token again returns **401**.
  - Reuse also revokes the whole token family, so the pair from test 13 stops working as well.
  - Test 15 still works because it uses an **access** token. Access tokens remain valid until they expire.
- **Logout (test 17):** takes the same `refresh_token` body and returns **204**.

## Fragile points

| # | Observation | Impact | Suggested fix (not applied) |
|---|---|---|---|
| 1 | **Cold start of about 49 s** on the first `/health` call, measured with Postman. The app is configured with min replicas 0, so this is consistent with scale-to-zero. | The first user after an idle period waits, and clients with short timeouts fail. | Set `minReplicas: 1` for demos (this costs money), or tell callers to retry. |
| 2 | **SQLite in `/tmp/quotes.db`** inside the container. | Data is **ephemeral**: lost on restart, new revision or scale-to-zero. Test IDs (for example quote `1`) are only valid within one session. | Azure SQL (the app already supports `Database:Provider=SqlServer`) or a mounted Azure Files volume. |
| 3 | **Collection endpoints have no authorization.** | Anyone can create collections or change them for any `ownerId` (test 10 used `ownerId: 1` without a token). | Require authentication and take the owner from the token, not from the request body. |
| 4 | **Missing `page`/`size` returns 400** (test 3). | Correct validation, but surprising for clients that expect defaults. | Document it, or default to `page=1&size=10`. |
| 5 | **Piece 6 Polly changes not deployed.** Azure still runs the Piece 4 image. | The resilience pipeline for the Entra ID HTTP client was verified only by integration tests (52/52), not in Azure. | `azd deploy` from `Day5/piece4`, then re-check the App Insights secret from Piece 5. |
| 6 | **Configuration applied through the CLI** (the App Insights secret from Piece 5 and the seed user from this piece) is not in Bicep. | `azd provision` or `azd up` would remove it. | Move these settings into `main.bicep` as secure parameters. |

## Evidence

The Postman collection export is `Day5/piece6/evidences/ThinkSchool – Quotes API – Smoke Tests.postman_collection.json`. **It is not yet a reliable record of the run:**

- It is stored under **Piece 6**, not `Day5/piece7/evidences/`.
- 9 requests are blank (`GET` with an empty URL): tests 2, 3, 4, 6, 11, 12, 14, 15 and 17.
- "successful login" appears twice, and test 16 is missing.
- No responses are saved, so the export does not show actual status codes.
- **It contains the seed user's email and password in plain text.** Remove or replace them with variables before committing.

## Conclusion

The deployed API works end to end in Azure:
- health and anonymous reads;
- JWT login;
- authorized creation and deletion of quotes, with ownership enforced;
- collection membership changes;
- refresh-token rotation with reuse detection;
- logout.

Every executed test returned its expected status. Only test 16 (404 after delete) still needs to be confirmed.

The deployment is fine for a demo, but not for production, because:
- data is lost on every restart;
- collections have no authorization;
- part of the configuration lives outside the infrastructure code;
- the latest resilience code (Piece 6) is not yet running in Azure.
