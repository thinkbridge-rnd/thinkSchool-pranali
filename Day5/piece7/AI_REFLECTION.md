# Day 5 – AI Reflection

## Where AI accelerated my work most

The biggest speed-up was in infrastructure and configuration files I would otherwise have written by trial and error:
- the azd and Bicep files (Piece 4);
- the Polly v8 resilience pipeline, with its strategies in the correct order (Piece 6);
- integration tests that make the retries and circuit breaker trigger in a predictable way (52/52 passing).

AI also helped me *read* the code. Before the Postman tests, it listed every endpoint, its policy and its request DTO. That showed me early that the app has no register endpoint, so the deployed container had no user to log in with.

## A subtly incorrect suggestion and how I caught it

In Piece 2, I moved the container base image to `aspnet:10.0-alpine` to make the image smaller. The first approach kept the publish command that targets the default `linux-x64` runtime. It looked reasonable and the build succeeded, with no warnings.

The problem appeared only at runtime. Alpine uses **musl**, not glibc, and the native SQLite library for `linux-x64` is built against glibc. The container started, but the first database request failed with `fcntl64: symbol not found`. I caught it because I called a real endpoint with `curl` instead of trusting the build and `/health`, which never touches SQLite. The fix was to publish with `-r linux-musl-x64`.

The same issue came back in Piece 4, when `azd package` reported "No artifacts". I switched to an explicit Dockerfile that publishes for musl.

The lesson for me: **a green build is not evidence.** AI suggestions that compile can still be wrong for a specific platform, and only running the real path catches that.

## My weakest competency and improvement plan

My weakest area is **Azure deployment and infrastructure**. I could follow the steps, but several problems showed how much I depended on guidance:
- a Bicep error about taking `location` from an existing resource;
- realising too late that SQLite in `/tmp` loses all data on scale-to-zero;
- applying the App Insights secret through the CLI, which a later `azd provision` would silently remove;
- discovering an unused duplicate Log Analytics workspace.

My plan:
1. Rebuild the Piece 4 infrastructure from an empty folder **without AI**, then compare it with the version I submitted.
2. Move every setting I applied through the CLI (the App Insights secret and the seed user) into Bicep as secure parameters, so `azd up` can rebuild everything.
3. Study the Container Apps revision and secret model and scale rules, using the AZ-204 learning path on Microsoft Learn.
4. Replace SQLite with Azure SQL, using the SQL Server provider the app already supports, and write down the cost difference.

## What surprised me about the pace of the week

In one week I went from a local API to:
- a container image;
- a Container Apps environment;
- an azd deployment;
- telemetry queried with KQL;
- a resilience pipeline;
- end-to-end smoke tests against the cloud.

What surprised me was *where* the time went. Writing code was fast. Most of my time went into verifying: reading real logs, redacting subscription IDs and emails from screenshots, and separating what I measured from what I assumed. AI made producing things much faster, but checking them stayed my job, and that is where most of the learning happened.
