using Microsoft.Net.Http.Headers;

namespace Kododo.Polyglot.Web.Pages.Shared;

/// <summary>
/// The texts of the sign-in pages in English and Polish, by their English text: in the language chosen in the panel,
/// which the pages' script copies to a cookie, then in the browser's.
/// </summary>
public sealed class PageTexts(IHttpContextAccessor accessor)
{
    public const string Cookie = "polyglot-language";

    public string Language { get; } = Choose(accessor.HttpContext!.Request);

    public string this[string text, params object[] arguments]
    {
        get
        {
            if (Language == "pl" && Polish.TryGetValue(text, out var polish))
                text = polish;
            return arguments.Length == 0 ? text : string.Format(text, arguments);
        }
    }

    private static string Choose(HttpRequest request)
    {
        if (request.Cookies[Cookie] is "pl" or "en")
            return request.Cookies[Cookie]!;
        return StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var accepted)
            ? accepted.OrderByDescending(a => a.Quality ?? 1)
                .Select(a => a.Value.Value?.Split('-')[0].ToLowerInvariant())
                .FirstOrDefault(l => l is "pl" or "en") ?? "en"
            : "en";
    }

    private static readonly Dictionary<string, string> Polish = new()
    {
        ["Sign in"] = "Zaloguj się",
        ["Sign in to manage translations."] = "Zaloguj się, aby zarządzać tłumaczeniami.",
        ["Try the demo"] = "Wypróbuj demo",
        ["Or sign in below. User name: {0}, password: {1}."] = "Możesz też zalogować się poniżej. Nazwa użytkownika: {0}, hasło: {1}.",
        ["or"] = "albo",
        ["Username"] = "Nazwa użytkownika",
        ["Password"] = "Hasło",
        ["Continue with {0}"] = "Zaloguj się przez {0}",
        ["Invalid username or password."] = "Nieprawidłowa nazwa użytkownika lub hasło.",
        ["Single sign-on failed."] = "Logowanie jednokrotne nie powiodło się.",
        ["Access denied"] = "Brak dostępu",
        ["Your account is not allowed to open this page."] = "Twoje konto nie może otworzyć tej strony.",
        ["Ask an administrator to change your role."] = "Poproś administratora o zmianę roli.",
        ["Back to Polyglot"] = "Wróć do Polyglota",
        ["Switch to light mode"] = "Jasny motyw",
        ["Switch to dark mode"] = "Ciemny motyw",
        [Demo.DemoOptions.DefaultNotice] = "To jest publiczne demo. Wszystkie zmiany widzą inni odwiedzający, a dane są regularnie przywracane.",
    };
}
