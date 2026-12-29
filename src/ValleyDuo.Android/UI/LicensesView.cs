using System;
using System.IO;
using System.Linq;
using System.Text;
using Android.App;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Shows the credits and the full license texts packed in Assets/licenses.
/// Several of the parts we ship require their license text to travel with the app.
/// </summary>
public static class LicensesView
{
    private const string Folder = "licenses";
    private const string Notices = "THIRD-PARTY-NOTICES.txt";

    public static void Show(Activity activity)
    {
        try
        {
            var files = (activity.Assets!.List(Folder) ?? Array.Empty<string>())
                .Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f != Notices)
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase);

            var options = files.Select(f => f == Notices
                ? new ActionMenuOption("Credits", "Who made the parts inside Valley Duo.", () => ShowText(activity, "Credits", f), Highlight: true)
                : new ActionMenuOption(Label(f), "", () => ShowText(activity, Label(f), f))).ToList();

            UiKit.ShowActionMenu(activity, "Credits & Licenses", "Valley Duo is built on these projects. Tap one to read its license.", options);
        }
        catch (Exception ex)
        {
            UiKit.ShowMessageModal(activity, "Couldn't open the licenses", ex.Message);
        }
    }

    private static string Label(string file) => Path.GetFileNameWithoutExtension(file)
        .Replace("-THIRD-PARTY-NOTICES", " (other notices)")
        .Replace("-LICENSE", "")
        .Replace("-COPYING", "")
        .Replace('-', ' ');

    private static void ShowText(Activity activity, string title, string file)
    {
        string text;
        using (var stream = activity.Assets!.Open($"{Folder}/{file}"))
        using (var reader = new StreamReader(stream))
            text = reader.ReadToEnd().Replace("\r\n", "\n");

        var theme = ThemeService.Active;
        UiKit.ShowModal(activity, title, null, (body, _) =>
        {
            // Some texts are over 100 KB. One huge text view is slow, so split them up.
            var chunk = new StringBuilder();
            void Flush()
            {
                if (chunk.Length == 0) return;
                body.AddView(UiKit.BodyText(activity, theme, chunk.ToString().TrimEnd('\n'), 11.5f));
                chunk.Clear();
            }
            foreach (var line in text.Split('\n'))
            {
                chunk.Append(line).Append('\n');
                if (chunk.Length > 4000) Flush();
            }
            Flush();
        }, new[] { new ModalAction("Close", () => { }, Primary: true) }, maxWidthDp: 640);
    }
}
