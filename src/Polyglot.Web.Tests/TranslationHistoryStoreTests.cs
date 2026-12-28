using Kododo.CultureWay.Core.Model;
using Kododo.CultureWay.Core.Store;
using Kododo.Polyglot.Web.History;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kododo.Polyglot.Web.Tests;

/// <summary>Without a database: the history write fails and is logged with the number of changes it would record.</summary>
public class TranslationHistoryStoreTests
{
    private sealed class RecordingStore : IStore
    {
        public List<Translation> Rows { get; } = [];
        public List<string> Calls { get; } = [];

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<Translation>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Translation>>([.. Rows]);

        public Task SetAsync(IReadOnlyCollection<Translation> translations, CancellationToken cancellationToken = default)
        {
            Calls.Add("Set");
            return Task.CompletedTask;
        }

        public Task DeleteAsync(IReadOnlyCollection<(string Key, string Culture)> keys, CancellationToken cancellationToken = default)
        {
            Calls.Add("Delete");
            return Task.CompletedTask;
        }

        public Task DeleteCultureAsync(string culture, CancellationToken cancellationToken = default)
        {
            Calls.Add("Delete");
            return Task.CompletedTask;
        }

        // What a transactional store such as PostgreSQL does.
        public Task SaveAsync(
            IReadOnlyCollection<Translation> translations,
            IReadOnlyCollection<(string Key, string Culture)> keysToDelete,
            CancellationToken cancellationToken = default)
        {
            Calls.Add("Save");
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> GetRemovedCulturesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(["de"]);
    }

    private sealed class CountingLogger : ILogger<TranslationHistoryStore>
    {
        public List<object?> Counts { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
                Counts.Add(values.FirstOrDefault(v => v.Key == "Count").Value);
        }
    }

    private static TranslationHistoryStore Create(IStore inner, ILogger<TranslationHistoryStore> logger)
        => new(inner, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new HttpContextAccessor(), TimeProvider.System, logger);

    [Fact]
    public async Task DeleteCultureRecordsOnlyTheDeletedLanguage()
    {
        var inner = new RecordingStore();
        inner.Rows.AddRange([new Translation("A", "fr", "a"), new Translation("A", "en", "b")]);
        var logger = new CountingLogger();
        await Create(inner, logger).DeleteCultureAsync("FR");
        Assert.Equal(["Delete"], inner.Calls);
        Assert.Equal([1], logger.Counts);
    }

    [Fact]
    public async Task Save_IsPassedOnAsOneCall_SoTheInnerStoreCanUseATransaction()
    {
        var inner = new RecordingStore();

        await Create(inner, new CountingLogger()).SaveAsync([new Translation("A", "en", "a")], [("B", "en")]);

        Assert.Equal(["Save"], inner.Calls);
    }

    [Fact]
    public async Task Save_RecordsTheDeletesAndTheWritesThatChangeSomething()
    {
        var inner = new RecordingStore();
        inner.Rows.AddRange([new Translation("Same", "en", "x"), new Translation("Gone", "en", "y"), new Translation("Edit", "en", "1")]);
        var logger = new CountingLogger();

        await Create(inner, logger).SaveAsync(
            [new Translation("Same", "en", "x"), new Translation("Edit", "en", "2"), new Translation("New", "en", "n")],
            [("Gone", "en"), ("Missing", "en")]);

        // Gone removed, Edit changed, New added; Same and Missing change nothing.
        Assert.Equal([3], logger.Counts);
    }

    [Fact]
    public async Task Save_ComparesCulturesIgnoringCase_AsThePostgreSqlStore()
    {
        var inner = new RecordingStore();
        inner.Rows.AddRange([new Translation("Same", "pl-pl", "x"), new Translation("Edit", "pl-pl", "1"), new Translation("Gone", "en", "y")]);
        var logger = new CountingLogger();

        await Create(inner, logger).SaveAsync(
            [new Translation("Same", "pl-PL", "x"), new Translation("Edit", "PL-pl", "2")],
            [("Gone", "EN"), ("Gone", "en")]);

        // Edit changed once and Gone removed once; Same is the same pair with the same value.
        Assert.Equal([2], logger.Counts);
    }

    [Fact]
    public async Task Set_SameValueInAnotherSpellingOfTheCulture_RecordsNothing()
    {
        var inner = new RecordingStore();
        inner.Rows.Add(new Translation("Same", "pl-pl", "x"));
        var logger = new CountingLogger();

        await Create(inner, logger).SetAsync([new Translation("Same", "pl-PL", "x")]);

        Assert.Empty(logger.Counts);
    }

    [Fact]
    public async Task Delete_TwoSpellingsOfOnePair_RecordsOneChange()
    {
        var inner = new RecordingStore();
        inner.Rows.Add(new Translation("Gone", "pl-pl", "x"));
        var logger = new CountingLogger();

        await Create(inner, logger).DeleteAsync([("Gone", "pl-PL"), ("Gone", "PL-PL")]);

        Assert.Equal([1], logger.Counts);
    }

    [Fact]
    public async Task RemovedCultures_ComeFromTheInnerStore()
        => Assert.Equal(["de"], await Create(new RecordingStore(), new CountingLogger()).GetRemovedCulturesAsync());
}
