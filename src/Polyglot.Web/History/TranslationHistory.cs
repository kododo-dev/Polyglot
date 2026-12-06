using Kododo.CultureWay;
using Kododo.CultureWay.Core.Model;
using Kododo.CultureWay.UI;
using Kododo.Polyglot.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kododo.Polyglot.Web.History;

/// <summary>What to show. <paramref name="From"/> and <paramref name="To"/> are UTC days, both included.</summary>
public sealed record HistoryFilter(string? Key, string? Culture, Guid? UserId, DateOnly? From = null, DateOnly? To = null);

public sealed record HistoryPage(IReadOnlyList<TranslationChange> Changes, long? OlderThan);

/// <summary>What an undo did.</summary>
/// <param name="Errors">Why nothing was undone; empty when it was.</param>
/// <param name="ChangedSince">The translation was changed again after this change, so it was left as it is.</param>
public sealed record UndoResult(string[] Errors, bool ChangedSince = false)
{
    public static readonly UndoResult Done = new([]);
}

/// <summary>Reads the change history and undoes single changes.</summary>
public sealed class TranslationHistory(AppDbContext db, EditorWriter writer, CultureWayOptions cultureWay)
{
    public const int PageSize = 50;

    /// <summary>
    /// The newest changes matching <paramref name="filter"/>, older than <paramref name="before"/> when
    /// given. <see cref="HistoryPage.OlderThan"/> is the cursor for the next page, or null on the last one.
    /// </summary>
    public async Task<HistoryPage> ListAsync(HistoryFilter filter, long? before, CancellationToken cancellationToken = default)
    {
        var query = db.TranslationChanges.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filter.Key))
            query = query.Where(c => EF.Functions.ILike(c.Key, "%" + EscapeLike(filter.Key.Trim()) + "%"));
        if (!string.IsNullOrWhiteSpace(filter.Culture))
            query = query.Where(c => c.Culture == filter.Culture);
        if (filter.UserId is { } userId)
            query = query.Where(c => c.UserId == userId);
        if (filter.From is { } from)
        {
            var start = StartOfDay(from);
            query = query.Where(c => c.ChangedAt >= start);
        }
        if (filter.To is { } to)
        {
            var end = StartOfDay(to.AddDays(1));
            query = query.Where(c => c.ChangedAt < end);
        }
        if (before is { } id)
            query = query.Where(c => c.Id < id);

        // One extra row tells whether there is another page.
        var rows = await query.OrderByDescending(c => c.Id).Take(PageSize + 1).ToListAsync(cancellationToken);
        return rows.Count > PageSize
            ? new HistoryPage(rows[..PageSize], rows[PageSize - 1].Id)
            : new HistoryPage(rows, null);
    }

    /// <summary>The cultures and users that appear in the history, for the filters.</summary>
    public async Task<(IReadOnlyList<string> Cultures, IReadOnlyList<(Guid Id, string Name)> Users)> FilterOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        var cultures = await db.TranslationChanges
            .Select(c => c.Culture).Distinct().OrderBy(c => c).ToListAsync(cancellationToken);

        // The latest name of each user, since a user may have been renamed.
        var users = await db.TranslationChanges
            .Where(c => c.UserId != null)
            .GroupBy(c => c.UserId!.Value)
            .Select(g => new { Id = g.Key, Name = g.OrderByDescending(c => c.Id).Select(c => c.UserName).First() })
            .ToListAsync(cancellationToken);

        return (cultures, users.OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).Select(u => (u.Id, u.Name)).ToList());
    }

    /// <summary>
    /// Sets a translation back to its value before the change: restores the old value, or removes
    /// the translation when the change added it. The undo goes through the store, so it is recorded too.
    /// Only while the translation still holds the value the change left and no later change of it is in the history:
    /// a later change is never overwritten.
    /// Runs as one of the editor's writes, so a save in the editor cannot come in between the check and the undo,
    /// and the editor's localizer sees the undo at once.
    /// </summary>
    public async Task<UndoResult> UndoAsync(long changeId, CancellationToken cancellationToken = default)
    {
        var change = await db.TranslationChanges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == changeId, cancellationToken);
        if (change is null)
            return new UndoResult(["This change no longer exists."]);

        return await writer.WriteAsync(async (store, ct) =>
        {
            // The culture as configured, so the store and the cache never get a second spelling of it (pl-pl and pl-PL).
            var culture = Array.Find(cultureWay.SupportedCultures, c => string.Equals(c, change.Culture, StringComparison.OrdinalIgnoreCase));
            if (culture is null)
                return new UndoResult([$"The language '{change.Culture}' is no longer in Polyglot, so its translations cannot be restored."]);

            var changedSince = new UndoResult(
                [$"{change.Key} ({culture}) was changed again after this change. Undo the later change first."],
                ChangedSince: true);

            // A later change of the same pair wins, even when it put the same value back (A to B, then B to C and C to B).
            var lowerCulture = change.Culture.ToLowerInvariant();
            var later = await db.TranslationChanges.AsNoTracking()
                .AnyAsync(c => c.Id > change.Id && c.Key == change.Key && c.Culture.ToLower() == lowerCulture, ct);
            if (later)
                return changedSince;

            var current = (await store.GetAllAsync(ct))
                .FirstOrDefault(t => t.Key == change.Key && string.Equals(t.Culture, culture, StringComparison.OrdinalIgnoreCase))
                ?.Value;
            if (current != change.NewValue)
                return changedSince;

            if (change.OldValue is null)
                await store.DeleteAsync([(change.Key, culture)], ct);
            else
                await store.SetAsync([new Translation(change.Key, culture, change.OldValue)], ct);

            return UndoResult.Done;
        }, cancellationToken);
    }

    private static DateTimeOffset StartOfDay(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static string EscapeLike(string value)
        => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
