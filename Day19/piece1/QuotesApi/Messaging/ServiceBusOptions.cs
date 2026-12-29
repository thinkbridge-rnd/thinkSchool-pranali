namespace QuotesApi.Messaging;

// The "ServiceBus" configuration section. None of these values is a secret: access is granted to
// an identity through Azure roles, not through a key in configuration.
public sealed class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    // For example "my-namespace.servicebus.windows.net".
    public string FullyQualifiedNamespace { get; set; } = string.Empty;

    public string TopicName { get; set; } = string.Empty;

    // The longest a request waits for a publish before giving up.
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
