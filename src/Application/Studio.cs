using System.Globalization;
using TVS.Core;

namespace TVS.Application;

public sealed class Studio(IProjectStore store)
{
    public string UiLanguage
    {
        get => store.UiLanguage ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en");
        set => store.UiLanguage = value is "en" or "de" ? value : throw new ArgumentException(nameof(value));
    }

    public (Project[] Projects, Guid[] Unavailable) Browse()
    {
        List<Project> projects = [];
        List<Guid> unavailable = [];
        foreach (var id in store.ProjectIds())
        {
            try { projects.Add(store.Load(id)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                unavailable.Add(id);
            }
        }
        return (projects.OrderBy(p => p.Name).ThenBy(p => p.Id).ToArray(), unavailable.ToArray());
    }

    public Project Resume(Guid id) => store.Load(id);
    public Project Create(string name) => store.Create(Validate(name));
    public Project AddCharacter(Guid project, string name) => store.AddCharacter(project, Validate(name));
    public Project Select(Guid project, Guid? character, Guid language) => store.Remember(project, character, language);

    private static string Validate(string name) =>
        name.Trim() is { Length: > 0 and <= 80 } clean && !clean.Any(char.IsControl)
            ? clean : throw new ArgumentException(nameof(name));
}
