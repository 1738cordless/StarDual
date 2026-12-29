using System;
using System.Threading;
using System.Threading.Tasks;

namespace TextCopy;

public static class ClipboardService
{
    public static Func<string?>? GetTextHandler { get; set; }
    public static Action<string>? SetTextHandler { get; set; }

    public static string? GetText() => GetTextHandler?.Invoke();

    public static Task<string?> GetTextAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(GetText());

    public static void SetText(string text) => SetTextHandler?.Invoke(text ?? string.Empty);

    public static Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        SetText(text);
        return Task.CompletedTask;
    }
}
