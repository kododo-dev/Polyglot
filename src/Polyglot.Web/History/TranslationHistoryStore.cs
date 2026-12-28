using System.Security.Claims;
using Kododo.CultureWay.Core.Model;
using Kododo.CultureWay.Core.Store;
using Kododo.Polyglot.Web.Data;

namespace Kododo.Polyglot.Web.History;

/// <summary>
/// Wraps the translation store and records every value it adds, changes or removes, with the
/// signed-in user. Each write is compared with what the store holds and only real differences are recorded.
/// Every member of <see cref="IStore"/> is passed on, so the inner store's own implementations (such as the
/// PostgreSQL transaction of <see cref="SaveAsync"/>) are used instead of the interface defaults.
/// </summary>
/// <remarks>
/// The store and the history are separate writes: the store is written first, and if the history
/// write then fails, the change stands and the failure is logged.
/// </remarks>
public sealed class TranslationHistoryStore(
    IStore inner,
    IServiceScopeFactory scopes,
    IHttpContextAccessor http,
    TimeProvider time,
    ILogger<TranslationHistoryStore> logger) : IStore
{
    public const string SystemUserName = "System";

    private const string ChangeSetItem = "polyglot.history.change-set";

    // Writes are compared with the store's state before them, so two of them must not interleave.
    private readonly SemaphoreSlim _writes = new(1, 1);

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => inner.InitializeAsync(cancellationToken);

    public Task<IReadOnlyList<Translation>> GetAllAsync(CancellationToken cancellationToken = default)
        => inner.GetAllAsync(cancellationToken);

    public async Task SetAsync(IReadOnlyCollection<Translation> translations, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken);
        try
        {
            var before = await CurrentValuesAsync(cancellationToken);
            var changes = new List<(string Key, string Culture, string? Old, string? New)>();

            // Last write wins per (key, culture), as in the store.
            foreach (var t in translations.GroupBy(t => (t.Key, t.Culture), PairComparer.Instance).Select(g => g.Last()))
            {
                var old = before.GetValueOrDefault((t.Key, t.Culture));
                if (old != t.Value)
                    changes.Add((t.Key, t.Culture, old, t.Value));
            }

            await inner.SetAsync(translations, cancellationToken);
            await RecordAsync(changes);
        }
        finally
        {
            _writes.Release();
        }
    }

    public async Task DeleteAsync(IReadOnlyCollection<(string Key, string Culture)> keys, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken);
        try
        {
            var before = await CurrentValuesAsync(cancellationToken);
            var changes = keys
                .Distinct(PairComparer.Instance)
                .Where(before.ContainsKey)
                .Select(k => (k.Key, k.Culture, (string?)before[k], (string?)null))
                .ToList();

            await inner.DeleteAsync(keys, cancellationToken);
            await RecordAsync(changes);
        }
        finally
        {
            _writes.Release();
        }
    }

    public async Task DeleteCultureAsync(string culture, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken);
        try
        {
            var before = await CurrentValuesAsync(cancellationToken);
            var changes = before.Where(pair => string.Equals(pair.Key.Culture, culture, StringComparison.OrdinalIgnoreCase))
                .Select(pair => (pair.Key.Key, pair.Key.Culture, (string?)pair.Value, (string?)null)).ToList();
            await inner.DeleteCultureAsync(culture, cancellationToken);
            await RecordAsync(changes);
        }
        finally
        {
            _writes.Release();
        }
    }

    public async Task SaveAsync(
        IReadOnlyCollection<Translation> translations,
        IReadOnlyCollection<(string Key, string Culture)> keysToDelete,
        CancellationToken cancellationToken = default)
    {
        if (translations.Count == 0 && keysToDelete.Count == 0)
            return;

        await _writes.WaitAsync(cancellationToken);
        try
        {
            var before = await CurrentValuesAsync(cancellationToken);

            // The deletes go first and the writes after them, as in the store.
            var after = new Dictionary<(string Key, string Culture), string>(before, PairComparer.Instance);
            foreach (var key in keysToDelete)
                after.Remove(key);
            foreach (var t in translations)
                after[(t.Key, t.Culture)] = t.Value;

            var changes = before.Keys.Union(after.Keys, PairComparer.Instance)
                .Select(k => (k.Key, k.Culture, Old: before.GetValueOrDefault(k), New: after.GetValueOrDefault(k)))
                .Where(c => c.Old != c.New)
                .ToList();

            await inner.SaveAsync(translations, keysToDelete, cancellationToken);
            await RecordAsync(changes);
        }
        finally
        {
            _writes.Release();
        }
    }

    public Task<IReadOnlyList<string>> GetSupportedCulturesAsync(CancellationToken cancellationToken = default)
        => inner.GetSupportedCulturesAsync(cancellationToken);

    public Task AddSupportedCultureAsync(string culture, CancellationToken cancellationToken = default)
        => inner.AddSupportedCultureAsync(culture, cancellationToken);

    public Task RemoveSupportedCultureAsync(string culture, CancellationToken cancellationToken = default)
        => inner.RemoveSupportedCultureAsync(culture, cancellationToken);

    public Task<IReadOnlyList<string>> GetRemovedCulturesAsync(CancellationToken cancellationToken = default)
        => inner.GetRemovedCulturesAsync(cancellationToken);

    public Task<string?> GetDefaultCultureAsync(CancellationToken cancellationToken = default)
        => inner.GetDefaultCultureAsync(cancellationToken);

    public Task SetDefaultCultureAsync(string culture, CancellationToken cancellationToken = default)
        => inner.SetDefaultCultureAsync(culture, cancellationToken);

    private async Task<Dictionary<(string Key, string Culture), string>> CurrentValuesAsync(CancellationToken cancellationToken)
    {
        var all = await inner.GetAllAsync(cancellationToken);
        // Cultures ignoring case, as the PostgreSQL store compares them (lower(culture)): a write of pl-PL
        // replaces the stored pl-pl. With both spellings stored, the first one counts, as in CultureWay's cache.
        var values = new Dictionary<(string Key, string Culture), string>(all.Count, PairComparer.Instance);
        foreach (var t in all)
            values.TryAdd((t.Key, t.Culture), t.Value);
        return values;
    }

    /// <summary>Compares (key, culture) pairs: keys exactly, cultures ignoring case.</summary>
    internal sealed class PairComparer : IEqualityComparer<(string Key, string Culture)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((string Key, string Culture) x, (string Key, string Culture) y) =>
            string.Equals(x.Key, y.Key, StringComparison.Ordinal) &&
            string.Equals(x.Culture, y.Culture, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Key, string Culture) obj) =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(obj.Key), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Culture));
    }

    private async Task RecordAsync(List<(string Key, string Culture, string? Old, string? New)> changes)
    {
        if (changes.Count == 0)
            return;

        var user = http.HttpContext?.User;
        var userId = Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        var userName = user?.FindFirstValue("display_name") ?? user?.Identity?.Name ?? SystemUserName;
        var changeSetId = ChangeSetId();
        var now = time.GetUtcNow();

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.TranslationChanges.AddRange(changes.Select(c => new TranslationChange
            {
                ChangeSetId = changeSetId,
                Key = c.Key,
                Culture = c.Culture,
                OldValue = c.Old,
                NewValue = c.New,
                UserId = userId,
                UserName = userName,
                ChangedAt = now,
            }));
            // Not the request's token: the store is already written, so the history should follow.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not record {Count} translation changes in the history.", changes.Count);
        }
    }

    // One id per request, so the deletes and updates of one save in the editor read as one change.
    private Guid ChangeSetId()
    {
        var items = http.HttpContext?.Items;
        if (items is null)
            return Guid.CreateVersion7();

        if (items[ChangeSetItem] is not Guid id)
            items[ChangeSetItem] = id = Guid.CreateVersion7();
        return id;
    }
}

// Compatibility with CultureWay 4.0.0-preview.1. The instance method takes precedence
// when building against the newer store contract.
internal static class LegacyCultureDeletion
{
    internal static async ValueTask<object?> InTransactionAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method) ||
            !http.Request.Path.Value!.TrimEnd('/').EndsWith("/api/DeleteCulture", StringComparison.OrdinalIgnoreCase))
            return await next(context);

        using var scope = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
        var result = await next(context);
        if (http.Response.StatusCode < 400) scope.Complete();
        return result;
    }

    internal static async Task DeleteCultureAsync(this IStore store, string culture, CancellationToken cancellationToken)
    {
        using var scope = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
        var rows = await store.GetAllAsync(cancellationToken);
        await store.DeleteAsync(rows.Where(t => string.Equals(t.Culture, culture, StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.Key, t.Culture)).ToArray(), cancellationToken);
        await store.RemoveSupportedCultureAsync(culture, cancellationToken);
        scope.Complete();
    }
}
