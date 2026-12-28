using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kododo.CultureWay.Core.Model;
using Kododo.CultureWay.Core.Store;
using Kododo.Polyglot.Web.Auth;
using Kododo.Polyglot.Web.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kododo.Polyglot.Web.Tests;

[Collection(PostgresCollection.Name)]
public sealed partial class HistoryTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string AdminPassword = "bootstrap-password-1";
    private const string EditorPassword = "editor-password-1";

    private readonly List<WebApplicationFactory<Program>> _factories = [];

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryPattern();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in _factories)
            await factory.DisposeAsync();
    }

    private async Task<WebApplicationFactory<Program>> CreateAppAsync()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", connectionString);
            b.UseSetting("Polyglot:Auth:Bootstrap:Password", AdminPassword);
            b.UseSetting("Polyglot:Cultures", "en,pl");
        });
        _factories.Add(factory);
        return factory;
    }

    private static async Task<HttpClient> SignInAsync(
        WebApplicationFactory<Program> factory, string username = "admin", string password = AdminPassword)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Password"] = password,
            ["__RequestVerificationToken"] = await AntiforgeryAsync(client, "/login"),
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return client;
    }

    private static async Task CreateEditorAsync(WebApplicationFactory<Program> factory, string username, string displayName)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var (user, errors) = await scope.ServiceProvider.GetRequiredService<UserService>()
            .CreateLocalAsync(username, displayName, EditorPassword, UserRole.Editor);
        Assert.True(user is not null, string.Join(" ", errors));
    }

    private static async Task<string> AntiforgeryAsync(HttpClient client, string url)
        => AntiforgeryPattern().Match(await client.GetStringAsync(url)).Groups[1].Value;

    // What the editor sends on save: every translation it holds, plus the keys to delete.
    // StringContent, because the editor's API needs a Content-Length.
    private static async Task SaveInEditorAsync(
        HttpClient client, (string Key, string Culture, string Value)[] translations, (string Key, string Culture)[]? delete = null)
    {
        var body = JsonSerializer.Serialize(new
        {
            translations = translations.Select(t => new
            {
                key = t.Key, culture = t.Culture, value = t.Value, hasExternalDefault = false, externalDefaultValue = (string?)null,
            }),
            keysToDelete = (delete ?? []).Select(k => new { key = k.Key, culture = k.Culture }),
        });
        var response = await client.PostAsync(
            "/translations/api/UpdateTranslations", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    private static async Task<List<TranslationChange>> ChangesAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .TranslationChanges.OrderBy(c => c.Id).ToListAsync();
    }

    private static async Task<string?> StoredValueAsync(WebApplicationFactory<Program> factory, string key, string culture)
        => (await factory.Services.GetRequiredService<IStore>().GetAllAsync())
            .SingleOrDefault(t => t.Key == key && t.Culture == culture)?.Value;

    private static Task<HttpResponseMessage> UndoAsync(HttpClient client, long id)
        => WayClient.PostAsync(client, "history", "Undo", new { id });

    /// <summary>The keys of the changes the history lists for <paramref name="query"/>, newest first.</summary>
    private static async Task<string[]> KeysAsync(HttpClient client, object query)
        => [.. (await WayClient.GetAsync(client, "history", "History", query)).GetProperty("changes").EnumerateArray()
            .Select(c => c.GetProperty("key").GetString()!)];

    [Fact]
    public async Task A_save_in_the_editor_records_only_the_values_that_changed()
    {
        var factory = await CreateAppAsync();
        await CreateEditorAsync(factory, "anna", "Anna Nowak");
        var client = await SignInAsync(factory, "anna", EditorPassword);

        await SaveInEditorAsync(client, [("Checkout.Pay", "en", "Pay"), ("Checkout.Pay", "pl", "Zapłać")]);
        // The editor sends everything again; only the Polish value differs.
        await SaveInEditorAsync(client, [("Checkout.Pay", "en", "Pay"), ("Checkout.Pay", "pl", "Zapłać teraz")]);

        var changes = await ChangesAsync(factory);
        Assert.Equal(3, changes.Count);

        Assert.All(changes.Take(2), c => Assert.Null(c.OldValue));
        Assert.Single(changes.Take(2).Select(c => c.ChangeSetId).Distinct());

        var edit = changes[2];
        Assert.Equal(("Checkout.Pay", "pl", "Zapłać", "Zapłać teraz"), (edit.Key, edit.Culture, edit.OldValue, edit.NewValue));
        Assert.Equal("Anna Nowak", edit.UserName);
        Assert.NotNull(edit.UserId);
        Assert.NotEqual(changes[0].ChangeSetId, edit.ChangeSetId);
    }

    [Fact]
    public async Task An_import_is_recorded_as_one_change_set_by_the_editor_who_ran_it()
    {
        var factory = await CreateAppAsync();
        await CreateEditorAsync(factory, "anna", "Anna Nowak");
        var client = await SignInAsync(factory, "anna", EditorPassword);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać")]);

        var file = Convert.ToBase64String(Encoding.UTF8.GetBytes("""
            { "Checkout.Pay": "Zapłać teraz", "Checkout.Total": "Razem" }
            """));
        var body = JsonSerializer.Serialize(new { fileName = "pl.json", contentBase64 = file, culture = "pl", onlyMissing = false });
        var response = await client.PostAsync(
            "/translations/api/ApplyImport", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        using (var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("error").ValueKind);
            Assert.Equal((1, 1), (result.RootElement.GetProperty("added").GetInt32(), result.RootElement.GetProperty("updated").GetInt32()));
        }

        var imported = (await ChangesAsync(factory)).Skip(1).ToList();
        Assert.Equal(2, imported.Count);
        Assert.Single(imported.Select(c => c.ChangeSetId).Distinct());
        Assert.All(imported, c => Assert.Equal("Anna Nowak", c.UserName));
        Assert.Contains(imported, c => (c.Key, c.OldValue, c.NewValue) == ("Checkout.Pay", "Zapłać", "Zapłać teraz"));
        Assert.Equal("Razem", await StoredValueAsync(factory, "Checkout.Total", "pl"));
    }

    [Fact]
    public async Task Deleting_a_key_records_the_removed_values_only()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Old.Key", "en", "Old")]);

        // The editor asks to delete the key in every language, including ones it never had.
        await SaveInEditorAsync(client, [], [("Old.Key", "en"), ("Old.Key", "pl")]);

        var removal = (await ChangesAsync(factory)).Last();
        Assert.Equal(("Old.Key", "en", "Old", (string?)null), (removal.Key, removal.Culture, removal.OldValue, removal.NewValue));
        Assert.Equal(2, (await ChangesAsync(factory)).Count);
    }

    [Fact]
    public async Task The_history_lists_changes_and_filters_them()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać"), ("Common.Cancel", "en", "Cancel")]);

        Assert.Equal(["Common.Cancel", "Checkout.Pay"], await KeysAsync(client, new { }));
        Assert.Equal(["Checkout.Pay"], await KeysAsync(client, new { key = "checkout" }));
        Assert.Equal(["Common.Cancel"], await KeysAsync(client, new { culture = "en" }));

        var options = await WayClient.GetAsync(client, "history", "History");
        Assert.Equal(["en", "pl"], options.GetProperty("cultures").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("admin", Assert.Single(options.GetProperty("users").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task The_history_filters_by_day_with_both_ends_included()
    {
        var factory = await CreateAppAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var (key, at) in new[]
                     {
                         ("Day.Before", new DateTimeOffset(2026, 9, 30, 23, 59, 59, TimeSpan.Zero)),
                         ("Day.First", new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero)),
                         ("Day.Last", new DateTimeOffset(2026, 10, 2, 23, 59, 59, TimeSpan.Zero)),
                         ("Day.After", new DateTimeOffset(2026, 10, 3, 0, 0, 0, TimeSpan.Zero)),
                     })
                db.TranslationChanges.Add(new TranslationChange
                {
                    ChangeSetId = Guid.NewGuid(), Key = key, Culture = "en", NewValue = key, UserName = "System", ChangedAt = at,
                });
            await db.SaveChangesAsync();
        }
        var client = await SignInAsync(factory);

        Assert.Equal(["Day.Last", "Day.First"], await KeysAsync(client, new { from = "2026-10-01", to = "2026-10-02" }));
    }

    [Fact]
    public async Task Undo_restores_the_old_value_and_is_recorded()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać")]);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płacę")]);
        var edit = (await ChangesAsync(factory)).Last();

        var response = await UndoAsync(client, edit.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Zapłać", await StoredValueAsync(factory, "Checkout.Pay", "pl"));
        var undo = (await ChangesAsync(factory)).Last();
        Assert.Equal(("Płacę", "Zapłać"), (undo.OldValue, undo.NewValue));
    }

    [Fact]
    public async Task Undo_refuses_a_change_that_a_later_one_replaced()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać")]);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płacę")]);
        var middle = (await ChangesAsync(factory)).Last();
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płać")]);
        var count = (await ChangesAsync(factory)).Count;

        var response = await UndoAsync(client, middle.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Płać", await StoredValueAsync(factory, "Checkout.Pay", "pl"));
        Assert.Equal(count, (await ChangesAsync(factory)).Count);
    }

    // Needs Docker (PostgreSQL); not run in the session that added it.
    [Fact]
    public async Task Undo_refuses_a_change_followed_by_a_later_one_that_put_the_value_back()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać")]);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płacę")]);
        var middle = (await ChangesAsync(factory)).Last();
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płać")]);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Płacę")]);

        // The value is again the one the middle change left, but a later change came after it.
        var response = await UndoAsync(client, middle.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Płacę", await StoredValueAsync(factory, "Checkout.Pay", "pl"));
    }

    // Needs Docker (PostgreSQL); not run in the session that added it.
    [Fact]
    public async Task Undo_writes_the_culture_as_configured()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        // Written outside the editor in another spelling of the culture, so the history holds "PL".
        var store = factory.Services.GetRequiredService<IStore>();
        await store.SetAsync([new Translation("Checkout.Pay", "PL", "Zapłać")]);
        await store.SetAsync([new Translation("Checkout.Pay", "PL", "Płacę")]);
        var edit = (await ChangesAsync(factory)).Last();
        Assert.Equal("PL", edit.Culture);

        var response = await UndoAsync(client, edit.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var stored = Assert.Single(await store.GetAllAsync(), t => t.Key == "Checkout.Pay");
        Assert.Equal(("pl", "Zapłać"), (stored.Culture, stored.Value));
    }

    [Fact]
    public async Task Undo_is_seen_by_the_localizer_at_once()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "en", "Pay")]);
        await SaveInEditorAsync(client, [("Checkout.Pay", "en", "Pay now")]);

        await UndoAsync(client, (await ChangesAsync(factory)).Last().Id);

        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
        try
        {
            var localizer = factory.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create("", "");
            Assert.Equal("Pay", localizer["Checkout.Pay"].Value);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task A_save_with_deletes_and_writes_records_both_as_one_change_set()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Old.Key", "en", "Old"), ("Kept.Key", "en", "Kept")]);

        await SaveInEditorAsync(client, [("New.Key", "en", "New"), ("Kept.Key", "en", "Kept")], delete: [("Old.Key", "en")]);

        var last = (await ChangesAsync(factory)).Skip(2).ToList();
        Assert.Equal(2, last.Count);
        Assert.Single(last.Select(c => c.ChangeSetId).Distinct());
        Assert.Contains(last, c => c is { Key: "Old.Key", OldValue: "Old", NewValue: null });
        Assert.Contains(last, c => c is { Key: "New.Key", OldValue: null, NewValue: "New" });
    }

    [Fact]
    public async Task Undoing_an_added_translation_removes_it()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("New.Key", "en", "New")]);

        await UndoAsync(client, (await ChangesAsync(factory)).Single().Id);

        Assert.Null(await StoredValueAsync(factory, "New.Key", "en"));
    }

    [Fact]
    public async Task FailedLanguageRemovalKeepsTranslationsAndHistory()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Keep.Key", "pl", "original")]);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE cultureway.removed_cultures ADD CONSTRAINT reject_pl CHECK (code <> 'pl')");

        try
        {
            var response = await client.PostAsync("/translations/api/DeleteCulture",
                new StringContent("""{"culture":"pl"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        catch (Npgsql.PostgresException ex) when (ex.ConstraintName == "reject_pl")
        {
            // TestServer propagates unhandled provider exceptions in development.
        }

        Assert.Equal("original", await StoredValueAsync(factory, "Keep.Key", "pl"));
        Assert.Single(await ChangesAsync(factory));
    }

    [Fact]
    public async Task Undo_refuses_a_language_that_was_removed()
    {
        var factory = await CreateAppAsync();
        var client = await SignInAsync(factory);
        await SaveInEditorAsync(client, [("Checkout.Pay", "pl", "Zapłać")]);
        var added = (await ChangesAsync(factory)).Single();
        var removed = await client.PostAsync("/translations/api/DeleteCulture",
            new StringContent("""{"culture":"pl"}""", Encoding.UTF8, "application/json"));
        Assert.True(removed.IsSuccessStatusCode);

        var response = await UndoAsync(client, added.Id);

        Assert.Contains("no longer in Polyglot", Assert.Single(await WayClient.ErrorsAsync(response)));
    }

    [Fact]
    public async Task Changes_outside_a_request_are_attributed_to_the_system()
    {
        var factory = await CreateAppAsync();

        await factory.Services.GetRequiredService<IStore>().SetAsync([new Translation("Seed.Key", "en", "Seed")]);

        var change = (await ChangesAsync(factory)).Single();
        Assert.Equal("System", change.UserName);
        Assert.Null(change.UserId);
    }

    [Fact]
    public async Task Editors_see_the_history_and_signed_out_visitors_do_not()
    {
        var factory = await CreateAppAsync();
        await CreateEditorAsync(factory, "anna", "Anna Nowak");

        var editor = await SignInAsync(factory, "anna", EditorPassword);
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync("/history/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await WayClient.PostAsync(editor, "history", "History")).StatusCode);

        var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await anonymous.GetAsync("/history/");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/login", page.Headers.Location?.AbsolutePath);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WayClient.PostAsync(anonymous, "history", "History")).StatusCode);
    }
}
