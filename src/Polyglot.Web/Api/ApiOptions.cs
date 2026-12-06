namespace Kododo.Polyglot.Web.Api;

/// <summary>Delivery API settings, read from <c>Polyglot:Api</c> (env prefix <c>Polyglot__Api__</c>).</summary>
public sealed class ApiOptions
{
    public const string SectionName = "Polyglot:Api";

    /// <summary>
    /// The read-only API consuming apps fetch translations from. Needs authentication to be enabled:
    /// without it there is no admin UI to issue or revoke a key with.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Requests allowed per key per minute, counted once the key is checked.</summary>
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>
    /// Requests allowed per client address per minute, counted before the key is checked, so that requests with
    /// invalid or random keys are limited too. Every app behind one address shares it, whatever key it sends.
    /// </summary>
    public int RequestsPerMinutePerAddress { get; set; } = 600;

    /// <summary>
    /// How long one read of every translation is reused before the store is read again. An edit reaches
    /// consuming apps within this, plus their own poll interval. <c>0</c> reads the store on every request.
    /// </summary>
    public int SnapshotCacheSeconds { get; set; } = 10;

    public OpenApiDocumentOptions OpenApi { get; set; } = new();

    public void Validate()
    {
        if (RequestsPerMinute <= 0)
            throw new InvalidOperationException("Polyglot__Api__RequestsPerMinute must be greater than zero.");
        if (RequestsPerMinutePerAddress <= 0)
            throw new InvalidOperationException("Polyglot__Api__RequestsPerMinutePerAddress must be greater than zero.");
        if (SnapshotCacheSeconds < 0)
            throw new InvalidOperationException("Polyglot__Api__SnapshotCacheSeconds must not be negative.");
    }
}

/// <summary>The OpenAPI document of the delivery API, read from <c>Polyglot:Api:OpenApi</c>.</summary>
public sealed class OpenApiDocumentOptions
{
    /// <summary>Serves <c>/openapi/v1.json</c> and <c>/openapi/v1.yaml</c>, without an API key: the schema is not a secret.</summary>
    public bool Enabled { get; set; } = true;
}
