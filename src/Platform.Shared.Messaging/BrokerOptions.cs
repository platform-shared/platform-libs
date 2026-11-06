namespace Platform.Shared.Messaging;

/// <summary>
/// Where the message broker is (the <c>RabbitMQ</c> section). A missing host stops the start — there is no silent
/// fallback to a local broker.
/// </summary>
public sealed class BrokerOptions
{
    /// <summary>The configuration section the broker settings are read from.</summary>
    public const string SectionName = "RabbitMQ";

    /// <summary>The broker: a host name (<c>rabbitmq</c>) or an AMQP address (<c>amqp://user:password@host:5672</c>).</summary>
    public string Host { get; set; } = string.Empty;
}
