namespace QuotesApi.BackgroundJobs;

// Work to do after a quote has been created.
// It carries only the quote's ID, never a DbContext, HttpContext or other request-scoped object:
// the job runs after the request has ended, so the worker loads the quote again in its own scope.
public sealed record QuoteCreatedJob(int QuoteId);
